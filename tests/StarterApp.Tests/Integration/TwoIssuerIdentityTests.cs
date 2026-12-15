using System.Net.Sockets;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using static StarterApp.Tests.Integration.TwoIssuerTestIdentity;

namespace StarterApp.Tests.Integration;

// Two issuers at once, each validated by its own bearer scheme against its own keys and audience, through the real host.
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class TwoIssuerIdentityTests : IAsyncLifetime
{
    private const string SharedSubject = "same-subject-in-both";

    private readonly ApiTestFixture _fixture;

    public TwoIssuerIdentityTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task EachIssuersOwnToken_IsAccepted()
    {
        await using var host = Host(_fixture);
        using var client = Client(host);

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", StaffToken()))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", CustomerToken()))).StatusCode);
    }

    [Fact]
    public async Task ATokenSignedWithOneIssuersKey_ClaimingTheOtherIssuer_IsRefused()
    {
        await using var host = Host(_fixture);
        using var client = Client(host);

        var staffKeyClaimingCustomers = CustomerToken(signingKey: TestJwtIdentity.SigningKey);
        var customersKeyClaimingStaff = TestJwtIdentity.CreateToken(signingKey: CustomersSigningKey);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", staffKeyClaimingCustomers))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", customersKeyClaimingStaff))).StatusCode);
    }

    [Fact]
    public async Task ATokenFromOneIssuer_CarryingTheOtherIssuersAudience_IsRefused()
    {
        await using var host = Host(_fixture);
        using var client = Client(host);

        var customersWithStaffAudience = CustomerToken(audience: TestJwtIdentity.Audience);
        var staffWithCustomersAudience = TestJwtIdentity.CreateToken(audience: CustomersAudience);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", customersWithStaffAudience))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", staffWithCustomersAudience))).StatusCode);
    }

    [Fact]
    public async Task ATokenWhoseIssuerIsNotConfigured_GetsTheInvalidTokenResponse()
    {
        await using var host = Host(_fixture);
        using var client = Client(host);

        var unknown = TestJwtIdentity.CreateToken(issuer: "https://unknown-idp.example.test/");
        var badSignature = TestJwtIdentity.CreateToken(signingKey: TestJwtIdentity.UntrustedKey);

        using var unknownResponse = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", unknown));
        using var badResponse = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", badSignature));

        Assert.Equal(HttpStatusCode.Unauthorized, unknownResponse.StatusCode);
        Assert.Equal(badResponse.StatusCode, unknownResponse.StatusCode);
        Assert.StartsWith("Bearer error=\"invalid_token\"", unknownResponse.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        Assert.StartsWith("Bearer error=\"invalid_token\"", badResponse.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneProviderUnreachable_RefusesOnlyItsOwnTokens_With503_AndTheOthersKeepWorking(bool staffIsDown)
    {
        var down = new ConfigurationManager<OpenIdConnectConfiguration>(
            $"http://127.0.0.1:{ClosedPort()}/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever { RequireHttps = false });
        await using var host = Host(_fixture, extraServices: services =>
        {
            services.PostConfigure<JwtBearerOptions>(staffIsDown ? JwtBearerDefaults.AuthenticationScheme : CustomersScheme, options =>
            {
                options.TokenValidationParameters.IssuerSigningKey = null;
                options.ConfigurationManager = down;
            });
            services.PostConfigure<JwtBearerOptions>(staffIsDown ? CustomersScheme : JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.TokenValidationParameters.IssuerSigningKey = null;
                options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                    StubProvider.DiscoveryAddress, new OpenIdConnectConfigurationRetriever(),
                    new StubProvider(staffIsDown ? CustomersIssuer : TestJwtIdentity.Issuer, staffIsDown ? CustomersSigningKey : TestJwtIdentity.SigningKey));
            });
        });
        using var client = Client(host);

        using var refused = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", staffIsDown ? StaffToken() : CustomerToken()));
        using var served = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", staffIsDown ? CustomerToken() : StaffToken()));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal("30", refused.Headers.RetryAfter?.ToString());
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
    }

    [Fact]
    public async Task TheSameSubject_UnderTwoIssuers_IsTwoPeople_ForOwnerScoping()
    {
        await using var host = Host(_fixture);
        using var client = Client(host);
        var staff = StaffToken(SharedSubject);
        var customer = CustomerToken(SharedSubject);

        var created = await client.SendAsync(Request(HttpMethod.Post, "/api/v1/products", staff,
            new CreateProductCommand { Name = "Staff product", Description = "a", Price = 10m, Currency = "USD", Stock = 10 }));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = (await created.Content.ReadFromJsonAsync<ProductDto>())!;

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Request(HttpMethod.Get, $"/api/v1/products/{product.Id}", customer))).StatusCode);
        var list = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/products", customer));
        Assert.DoesNotContain("Staff product", await list.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var change = await client.SendAsync(Request(HttpMethod.Put, $"/api/v1/products/{product.Id}", customer,
            new UpdateProductCommand { Id = product.Id, Name = "Taken", Description = "x", Price = 1m, Currency = "USD", Stock = 1 }));
        Assert.False(change.IsSuccessStatusCode, $"the other issuer's same subject changed the product: {(int)change.StatusCode}");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Request(HttpMethod.Get, $"/api/v1/products/{product.Id}", staff))).StatusCode);

        Assert.Equal([SharedSubject], await OwnersAsync("products"));
        var own = await client.SendAsync(Request(HttpMethod.Post, "/api/v1/products", customer,
            new CreateProductCommand { Name = "Customer product", Description = "b", Price = 10m, Currency = "USD", Stock = 10 }));
        Assert.Equal(HttpStatusCode.Created, own.StatusCode);
        Assert.Equal([$"{Customers}#{SharedSubject}", SharedSubject], await OwnersAsync("products"));
    }

    [Fact]
    public async Task TheSameSubjectAndKey_UnderTwoIssuers_AreTwoIdempotencyRecords()
    {
        await using var host = Host(_fixture);
        using var client = Client(host);

        var staffOrder = await PlaceOrderAsync(client, StaffToken(SharedSubject), "shared-key-1");
        var customerOrder = await PlaceOrderAsync(client, CustomerToken(SharedSubject), "shared-key-1");

        Assert.NotEqual(staffOrder, customerOrder);
        Assert.Equal([$"{Customers}#{SharedSubject}", SharedSubject], await OwnersAsync("idempotency_records"));
    }

    [Fact]
    public async Task EachIssuer_SuppliesTheTenantFromItsOwnClaim_AndATokenWithoutItHasNoIdentity()
    {
        await using var host = Host(_fixture);
        using var client = Client(host);

        var staffInA = StaffToken(SharedSubject, tenantId: "tenant-a");
        var chosen = await client.SendAsync(Request(HttpMethod.Put, "/api/v1/settings/appearance", staffInA, new UpdateTenantSettingsCommand { Palette = "sky" }));
        Assert.Equal(HttpStatusCode.OK, chosen.StatusCode);

        var customerInB = CustomerToken(SharedSubject, tenantId: "tenant-b");
        var other = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", customerInB));
        Assert.DoesNotContain("sky", await other.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // The customers issuer's tenant is org_id; its tid claim is not read.
        var tidOnly = CustomerToken(SharedSubject, tenantId: null, extraClaims: new Dictionary<string, object> { ["tid"] = "tenant-a" });
        using var noTenant = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", tidOnly));
        Assert.Equal(HttpStatusCode.Unauthorized, noTenant.StatusCode);
        Assert.Contains("invalid_token", noTenant.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);

        Assert.Equal(["tenant-a"], await TenantsAsync("tenant_settings"));
    }

    [Fact]
    public async Task AnElevatedScopeInAnotherIssuersToken_IsRefusedOnTheRouteThatNeedsIt_UnlessThatIssuerIsSetToGrantIt()
    {
        var change = new UpdateTenantSettingsCommand { Palette = "sky" };
        await using (var host = Host(_fixture))
        {
            using var client = Client(host);

            using var refused = await client.SendAsync(Request(HttpMethod.Put, "/api/v1/settings/appearance", CustomerToken(), change));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Contains("insufficient_scope", refused.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
            Assert.Empty(await TenantsAsync("tenant_settings"));

            using var staff = await client.SendAsync(Request(HttpMethod.Put, "/api/v1/settings/appearance", StaffToken(), change));
            Assert.Equal(HttpStatusCode.OK, staff.StatusCode);
        }

        await using var granting = Host(_fixture, new Dictionary<string, string?> { ["Identity:Issuers:customers:GrantsElevatedScopes"] = "true" });
        using var grantingClient = Client(granting);
        using var admitted = await grantingClient.SendAsync(Request(HttpMethod.Put, "/api/v1/settings/appearance", CustomerToken(), change));
        Assert.Equal(HttpStatusCode.OK, admitted.StatusCode);
    }

    [Fact]
    public void EveryElevatedScope_IsRequiredByARoute()
    {
        var required = _fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .SelectMany(endpoint => endpoint.Metadata.GetOrderedMetadata<ScopeRequiredMetadata>())
            .Select(metadata => metadata.Scope)
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(ElevatedScopes.All);
        Assert.All(ElevatedScopes.All, scope => Assert.Contains(scope, required));
    }

    [Fact]
    public async Task ADefaultIssuerSubject_ShapedLikeAnotherIssuers_HasNoIdentity()
    {
        await using var host = Host(_fixture);
        using var client = Client(host);

        using var response = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/settings/appearance", StaffToken($"{Customers}#{SharedSubject}")));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("invalid_token", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
    }

    private static async Task<Guid> PlaceOrderAsync(HttpClient client, string token, string idempotencyKey)
    {
        var customer = await client.SendAsync(Request(HttpMethod.Post, "/api/v1/customers", token, new CreateCustomerCommand { Name = "Buyer", Email = "buyer@example.test" }));
        Assert.Equal(HttpStatusCode.Created, customer.StatusCode);
        var product = await client.SendAsync(Request(HttpMethod.Post, "/api/v1/products", token,
            new CreateProductCommand { Name = "Thing", Description = "t", Price = 1m, Currency = "USD", Stock = 5 }));
        Assert.Equal(HttpStatusCode.Created, product.StatusCode);
        using var order = Request(HttpMethod.Post, "/api/v1/orders", token, new CreateOrderCommand
        {
            CustomerId = (await customer.Content.ReadFromJsonAsync<CustomerDto>())!.Id,
            Items = [new CreateOrderItemCommand { ProductId = (await product.Content.ReadFromJsonAsync<ProductDto>())!.Id, Quantity = 1 }],
        });
        order.Headers.Add("Idempotency-Key", idempotencyKey);
        var placed = await client.SendAsync(order);
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        return (await placed.Content.ReadFromJsonAsync<OrderDto>())!.Id;
    }

    private Task<List<string>> OwnersAsync(string table) => ColumnAsync(table, "owner_subject");

    private Task<List<string>> TenantsAsync(string table) => ColumnAsync(table, "tenant_id");

    private async Task<List<string>> ColumnAsync(string table, string column)
    {
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var command = dataSource.CreateCommand($"SELECT DISTINCT {column} FROM {table} ORDER BY 1");
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync())
            values.Add(reader.GetString(0));
        return values;
    }

    private static int ClosedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class StubProvider(string issuer, RsaSecurityKey key) : IDocumentRetriever
    {
        public const string DiscoveryAddress = "https://stub-idp.example.test/.well-known/openid-configuration";
        private const string KeysAddress = "https://stub-idp.example.test/keys";

        public Task<string> GetDocumentAsync(string address, CancellationToken cancel)
        {
            if (address == DiscoveryAddress)
                return Task.FromResult(JsonSerializer.Serialize(new Dictionary<string, string> { ["issuer"] = issuer, ["jwks_uri"] = KeysAddress }));

            var parameters = key.Rsa.ExportParameters(false);
            return Task.FromResult(JsonSerializer.Serialize(new
            {
                keys = new[]
                {
                    new Dictionary<string, string>
                    {
                        ["kty"] = "RSA", ["use"] = "sig", ["alg"] = "RS256", ["kid"] = key.KeyId!,
                        ["n"] = Base64UrlEncoder.Encode(parameters.Modulus), ["e"] = Base64UrlEncoder.Encode(parameters.Exponent),
                    },
                },
            }));
        }
    }
}
