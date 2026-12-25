
namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class ProblemDetailsTests : IAsyncLifetime
{
    private readonly ApiTestFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProblemDetailsTests(ApiTestFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    public async ValueTask InitializeAsync()
    {
        try
        {
            _output.WriteLine("Resetting database for Problem Details test");
            await _fixture.ResetDatabaseAsync();
            _output.WriteLine("Database reset complete");
        }
        catch (Exception ex)
        {
            _output.WriteLine($"Error during database reset: {ex.GetType().Name}");
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData("[null]", "Items[0]")]
    [InlineData("[{\"productId\":1,\"quantity\":1},null]", "Items[1]")]
    public async Task CreateOrder_WithNullItem_ShouldReturnIndexedValidationProblem(string itemsJson, string propertyName)
    {
        using var content = new StringContent($$"""{"customerId":1,"items":{{itemsJson}}}""", System.Text.Encoding.UTF8, "application/json");
        var response = await _fixture.Client.PostAsync("/api/v1/orders", content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        AssertValidationError(problem, propertyName, "Order item must not be null");
    }

    [Fact]
    public async Task GetCustomer_ThatDoesNotExist_ShouldReturnProblemDetails()
    {
        // The endpoint returns a bare 404; the body comes from UseStatusCodePages through the
        // registered problem-details service. Pinning the wire shape here keeps that middleware
        // from being dropped or reordered without a failing test.
        var response = await _fixture.Client.GetAsync("/api/v1/customers/999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(404, problemDetails.Status);
        Assert.Equal("Not Found", problemDetails.Title);
    }

    [Fact]
    public async Task CreateCustomer_WithInvalidEmail_ShouldReturnProblemDetails()
    {
        // Arrange
        var invalidCustomer = new CreateCustomerCommand
        {
            Name = "John Doe",
            Email = "invalid-email-format"
        };

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", invalidCustomer);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var responseContent = await response.Content.ReadAsStringAsync();
        _output.WriteLine($"Raw response content: {responseContent}");

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(400, problemDetails.Status);
        Assert.Equal("Bad Request", problemDetails.Title);
        Assert.NotNull(problemDetails.Type);
        AssertValidationError(problemDetails, nameof(CreateCustomerCommand.Email), "Email must be a valid email address");

        _output.WriteLine($"Problem Details response: {JsonSerializer.Serialize(problemDetails, new JsonSerializerOptions { WriteIndented = true })}");
    }

    [Fact]
    public async Task CreateCustomer_WithEmptyName_ShouldReturnProblemDetails()
    {
        // Arrange
        var invalidCustomer = new CreateCustomerCommand
        {
            Name = "",
            Email = "john.doe@example.com"
        };

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", invalidCustomer);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(400, problemDetails.Status);
        Assert.Equal("Bad Request", problemDetails.Title);
        Assert.NotNull(problemDetails.Type);

        _output.WriteLine($"Problem Details response: {JsonSerializer.Serialize(problemDetails, new JsonSerializerOptions { WriteIndented = true })}");
    }

    [Fact]
    public async Task CreateCustomer_WithDuplicateEmail_ShouldReturnConflictProblemDetails()
    {
        var customer = new CreateCustomerCommand
        {
            Name = "John Doe",
            Email = "john.doe@example.com"
        };

        var firstResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", customer);
        firstResponse.EnsureSuccessStatusCode();

        var duplicateResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", customer);

        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        var problemDetails = await duplicateResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(409, problemDetails.Status);
        Assert.Equal("Conflict", problemDetails.Title);
        Assert.Equal("A customer with that email already exists", problemDetails.Detail);
    }

    [Fact]
    public async Task CancelOrder_Twice_ShouldSayWhyInTheConflict()
    {
        var customerResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/customers",
            new CreateCustomerCommand { Name = "Rule Tester", Email = "rule.tester@example.com" });
        customerResponse.EnsureSuccessStatusCode();
        var customer = await customerResponse.Content.ReadFromJsonAsync<CustomerDto>();
        Assert.NotNull(customer);
        var productResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/products",
            new CreateProductCommand { Name = "Rule Product", Description = "For the conflict detail", Price = 10m, Currency = "AUD", Stock = 5 });
        productResponse.EnsureSuccessStatusCode();
        var product = await productResponse.Content.ReadFromJsonAsync<ProductDto>();
        Assert.NotNull(product);
        var orderResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", OrderCommands.SimpleOrder(customer.Id, product.Id));
        orderResponse.EnsureSuccessStatusCode();
        var order = await orderResponse.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(order);
        (await _fixture.Client.PostAsync($"/api/v1/orders/{order.Id}/cancel", null)).EnsureSuccessStatusCode();

        var response = await _fixture.Client.PostAsync($"/api/v1/orders/{order.Id}/cancel", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal("Conflict", problemDetails.Title);
        Assert.Equal("Cannot transition from Cancelled to Cancelled", problemDetails.Detail);
    }

    [Fact]
    public async Task GetOrdersByStatus_WithAnUnknownStatus_ShouldSayWhichInTheBadRequest()
    {
        var response = await _fixture.Client.GetAsync("/api/v1/orders/status/NoSuchStatus");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal("Bad Request", problemDetails.Title);
        Assert.StartsWith("Invalid status 'NoSuchStatus'. Valid values: ", problemDetails.Detail);
    }

    [Fact]
    public async Task UpdateCustomer_ThatDoesNotExist_ShouldSayWhichInTheNotFound()
    {
        var response = await _fixture.Client.PutAsJsonAsync("/api/v1/customers/999999",
            new UpdateCustomerCommand { Id = 999999, Name = "Nobody", Email = "nobody@example.com" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal("Not Found", problemDetails.Title);
        Assert.Equal("Customer with ID 999999 not found", problemDetails.Detail);
    }

    [Fact]
    public async Task CreateProduct_WithNegativePrice_ShouldReturnProblemDetails()
    {
        // Arrange
        var invalidProduct = new CreateProductCommand
        {
            Name = "Test Product",
            Description = "Test Description",
            Price = -10.99m,
            Currency = "USD",
            Stock = 100
        };

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/products", invalidProduct);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(400, problemDetails.Status);
        Assert.Equal("Bad Request", problemDetails.Title);
        Assert.NotNull(problemDetails.Type);

        _output.WriteLine($"Problem Details response: {JsonSerializer.Serialize(problemDetails, new JsonSerializerOptions { WriteIndented = true })}");
    }

    [Fact]
    public async Task CreateProduct_WithNegativeStock_ShouldReturnProblemDetails()
    {
        // Arrange
        var invalidProduct = new CreateProductCommand
        {
            Name = "Test Product",
            Description = "Test Description",
            Price = 10.99m,
            Currency = "USD",
            Stock = -5
        };

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/products", invalidProduct);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(400, problemDetails.Status);
        Assert.Equal("Bad Request", problemDetails.Title);
        Assert.NotNull(problemDetails.Type);

        _output.WriteLine($"Problem Details response: {JsonSerializer.Serialize(problemDetails, new JsonSerializerOptions { WriteIndented = true })}");
    }

    [Fact]
    public async Task CreateCustomer_WithNameExceedingDatabaseLimit_ShouldReturnProblemDetails()
    {
        var invalidCustomer = new CreateCustomerCommand
        {
            Name = new string('a', Customer.MaxNameLength + 1),
            Email = "john.doe@example.com"
        };

        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", invalidCustomer);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(400, problemDetails.Status);
        Assert.Equal("Bad Request", problemDetails.Title);
    }

    [Fact]
    public async Task CreateProduct_WithDescriptionExceedingDatabaseLimit_ShouldReturnProblemDetails()
    {
        var invalidProduct = new CreateProductCommand
        {
            Name = "Test Product",
            Description = new string('d', Product.MaxDescriptionLength + 1),
            Price = 10.99m,
            Currency = "USD",
            Stock = 100
        };

        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/products", invalidProduct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(400, problemDetails.Status);
        Assert.Equal("Bad Request", problemDetails.Title);
    }

    [Fact]
    public async Task GetCustomer_WithNonExistentId_ShouldReturnNotFoundProblemDetails()
    {
        // Arrange
        var nonExistentId = 99999;

        // Act
        var response = await _fixture.Client.GetAsync($"/api/v1/customers/{nonExistentId}");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(404, problemDetails.Status);
        Assert.Equal("Not Found", problemDetails.Title);
        Assert.NotNull(problemDetails.Type);

        _output.WriteLine($"Problem Details response: {JsonSerializer.Serialize(problemDetails, new JsonSerializerOptions { WriteIndented = true })}");
    }

    [Fact]
    public async Task GetProduct_WithNonExistentId_ShouldReturnNotFoundProblemDetails()
    {
        // Arrange
        var nonExistentId = 99999;

        // Act
        var response = await _fixture.Client.GetAsync($"/api/v1/products/{nonExistentId}");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(404, problemDetails.Status);
        Assert.Equal("Not Found", problemDetails.Title);
        Assert.NotNull(problemDetails.Type);

        _output.WriteLine($"Problem Details response: {JsonSerializer.Serialize(problemDetails, new JsonSerializerOptions { WriteIndented = true })}");
    }

    [Fact]
    public async Task UpdateCustomer_WithNonExistentId_ShouldReturnNotFoundProblemDetails()
    {
        // Arrange
        var nonExistentId = 99999;
        var updateCommand = new UpdateCustomerCommand
        {
            Id = nonExistentId,
            Name = "Updated Name",
            Email = "updated@example.com"
        };

        // Act
        var response = await _fixture.Client.PutAsJsonAsync($"/api/v1/customers/{nonExistentId}", updateCommand);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(404, problemDetails.Status);
        Assert.Equal("Not Found", problemDetails.Title);
        Assert.NotNull(problemDetails.Type);

        _output.WriteLine($"Problem Details response: {JsonSerializer.Serialize(problemDetails, new JsonSerializerOptions { WriteIndented = true })}");
    }

    [Fact]
    public async Task CreateProduct_WithLongCurrency_ShouldReturnProblemDetails()
    {
        // Arrange
        var invalidProduct = new CreateProductCommand
        {
            Name = "Test Product",
            Description = "Test Description",
            Price = 10.99m,
            Currency = "USDT", // 4 characters, exceeds 3 character limit
            Stock = 100
        };

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/products", invalidProduct);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(400, problemDetails.Status);
        Assert.Equal("Bad Request", problemDetails.Title);
        Assert.NotNull(problemDetails.Type);

        _output.WriteLine($"Problem Details response: {JsonSerializer.Serialize(problemDetails, new JsonSerializerOptions { WriteIndented = true })}");
    }

    [Fact]
    public async Task CreateProduct_WithNonLetterCurrency_ShouldReturnProblemDetails()
    {
        var invalidProduct = new CreateProductCommand
        {
            Name = "Test Product",
            Description = "Test Description",
            Price = 10.99m,
            Currency = "12!",
            Stock = 100
        };

        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/products", invalidProduct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(400, problemDetails.Status);
        Assert.Equal("Bad Request", problemDetails.Title);
        AssertValidationError(problemDetails, nameof(CreateProductCommand.Currency), "Currency must be a 3-letter ISO code");
    }

    private static void AssertValidationError(ProblemDetails problemDetails, string propertyName, string errorMessage)
    {
        Assert.True(problemDetails.Extensions.TryGetValue("errors", out var errorsValue),
            "ProblemDetails should include validation errors.");

        var errors = Assert.IsType<JsonElement>(errorsValue);
        Assert.True(errors.TryGetProperty(propertyName, out var propertyErrors),
            $"ProblemDetails validation errors should include '{propertyName}'.");

        Assert.Contains(propertyErrors.EnumerateArray(), error => error.GetString() == errorMessage);
    }

    [Fact]
    public async Task ErrorResponses_ShouldKeepSecurityHeadersAndCorrelationId()
    {
        // UseExceptionHandler clears the response before writing ProblemDetails. The security
        // headers and the correlation echo are applied via OnStarting so they survive that reset;
        // this pins it on both a mapped 404 and a validation 400.
        var notFound = await _fixture.Client.GetAsync("/api/v1/products/999999");
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        AssertHardenedErrorResponse(notFound);

        var badRequest = await _fixture.Client.PostAsJsonAsync("/api/v1/customers",
            new CreateCustomerCommand { Name = "John Doe", Email = "invalid-email-format" });
        Assert.Equal(HttpStatusCode.BadRequest, badRequest.StatusCode);
        AssertHardenedErrorResponse(badRequest);
    }

    [Fact]
    public async Task WhatTheApiSaysAboutAPerson_IsNotKeptByTheBrowser()
    {
        var read = await _fixture.Client.GetAsync("/api/v1/customers");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.True(read.Headers.CacheControl?.NoStore);

        var refused = await _fixture.Client.GetAsync("/api/v1/customers/99999");
        Assert.True(refused.Headers.CacheControl?.NoStore);
    }

    private static void AssertHardenedErrorResponse(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues("X-Correlation-ID", out var correlation) && correlation.Single().Length > 0,
            "error responses must echo X-Correlation-ID so support can find the archive blob");
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", response.Headers.GetValues("Referrer-Policy").Single());
    }
}
