using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Azure.AppContainers;
using Aspire.Hosting.Testing;
using Azure.Provisioning.AppContainers;
using Microsoft.Extensions.Logging.Abstractions;

namespace StarterApp.AppHost.Tests;

public class PublishedShapeTests
{
    private const string AcknowledgementSetting = "DEPLOY_ACK_DEV_IDP";
    private static readonly string[] PublishArguments = ["--operation", "publish", "--publisher", "default"];

    [Fact]
    public async Task Publishing_WithoutTheDevIdentityProviderAcknowledgement_IsRefused()
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => CreatePublishedAsync(acknowledged: null));

        var refusal = Assert.IsType<InvalidOperationException>(exception.GetBaseException());
        Assert.StartsWith("Refusing to publish", refusal.Message);
        Assert.Contains("DEPLOY_ACK_DEV_IDP=true", refusal.Message);
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("True")]
    [InlineData("TRUE")]
    [InlineData("1")]
    [InlineData(" true")]
    public async Task Publishing_WithAnAcknowledgementOtherThanTrue_IsRefused(string acknowledged)
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => CreatePublishedAsync(acknowledged));

        Assert.StartsWith("Refusing to publish", Assert.IsType<InvalidOperationException>(exception.GetBaseException()).Message);
    }

    // Configuration reads a key in any case and from any source, so each of these was once taken for the acknowledgement.
    [Theory]
    [InlineData("--deploy_ack_dev_idp=true")]
    [InlineData("/DEPLOY_ACK_DEV_IDP=true")]
    [InlineData("--Deploy_Ack_Dev_Idp", "true")]
    public async Task Publishing_AcknowledgedOnlyThroughConfiguration_IsRefused(params string[] settings)
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => CreatePublishedAsync(acknowledged: null, settings));

        Assert.StartsWith("Refusing to publish", Assert.IsType<InvalidOperationException>(exception.GetBaseException()).Message);
    }

    [Fact]
    public async Task Published_TheResourcesAreTheAzureOnes_AndTheRunModeOnlyOnesAreLeftOut()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");

        Assert.IsType<AzureContainerAppEnvironmentResource>(Resource(appHost, "aca"));
        Assert.IsType<AzurePostgresFlexibleServerResource>(Resource(appHost, "postgres"));
        Assert.IsType<AzureManagedRedisResource>(Resource(appHost, "redis"));
        Assert.IsType<AzureStorageResource>(Resource(appHost, "storage"));
        Assert.IsType<AzureServiceBusResource>(Resource(appHost, "servicebus"));
        Assert.IsType<AzureKeyVaultResource>(Resource(appHost, "keyvault"));
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name is "seq" or "web");
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name.EndsWith("-password", StringComparison.Ordinal) && resource.Name != "keycloak-admin-password");
    }

    [Fact]
    public async Task Published_TheMigratorIsAContainerAppJobStartedByHand_FromItsOwnDockerfile()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");
        var migrator = Resource(appHost, "migrator");

        Assert.Empty(migrator.Annotations.OfType<AzureContainerAppCustomizationAnnotation>());
        var job = Customized<ContainerAppJob, AzureContainerAppJobCustomizationAnnotation>(migrator, "migrator", (annotation, infrastructure, job) => annotation.Configure(infrastructure, job));
        Assert.Equal(ContainerAppJobTriggerType.Manual, job.Configuration.TriggerType.Value);
        AssertBuiltFrom(migrator, "src/StarterApp.DbMigrator/Dockerfile");
    }

    [Fact]
    public async Task Published_EveryPublicIngressIsLimitedToTheOperator_AndTheWorkerHasNone()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");

        foreach (var name in new[] { "api", "keycloak" })
        {
            var resource = Resource(appHost, name);
            Assert.Contains(((IResourceWithEndpoints)resource).GetEndpoints(), endpoint => endpoint.EndpointAnnotation.IsExternal);
            var app = Customized<ContainerApp, AzureContainerAppCustomizationAnnotation>(resource, name, (annotation, infrastructure, app) => annotation.Configure(infrastructure, app));
            var rule = Assert.Single(app.Configuration.Ingress.IPSecurityRestrictions).Value!;
            Assert.Equal("operator", rule.Name.Value);
            Assert.Equal(ContainerAppIPRuleAction.Allow, rule.Action.Value);
        }

        var functions = (IResourceWithEndpoints)Resource(appHost, "functions");
        Assert.DoesNotContain(functions.GetEndpoints(), endpoint => endpoint.EndpointAnnotation.IsExternal);
    }

    [Fact]
    public async Task Published_TheApiAndTheWorkerSignInToTheDatabaseAsTheirOwnIdentities_WithoutAPassword()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");

        foreach (var (name, identity) in new[] { ("api", "api-identity"), ("functions", "functions-identity") })
        {
            var environment = await PublishedEnvironmentAsync(appHost, name);
            Assert.Equal($"Host={{postgres.outputs.hostName}};Database=database;Username={{{identity}.outputs.principalName}}", environment["ConnectionStrings__database"]);
            Assert.Same(Resource(appHost, identity), Assert.Single(Resource(appHost, name).Annotations.OfType<AppIdentityAnnotation>()).IdentityResource);
        }

        var migrator = await PublishedEnvironmentAsync(appHost, "migrator");
        Assert.Equal("{api-identity.outputs.principalId}", migrator["DatabaseLogins__Api__PrincipalId"]);
        Assert.Equal("{functions-identity.outputs.principalId}", migrator["DatabaseLogins__Functions__PrincipalId"]);
        Assert.DoesNotContain(migrator.Keys, key => key.EndsWith("__Password", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Published_OnlyTheMigratorIsMadeTheDatabaseAdministrator()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");
        var postgres = Resource(appHost, "postgres");

        var administrators = appHost.Resources
            .Where(resource => resource.Annotations.OfType<RoleAssignmentAnnotation>().Any(assignment => assignment.Target == postgres))
            .Select(resource => resource.Name);
        Assert.Equal(["migrator"], administrators);
        Assert.Empty(postgres.Annotations.OfType<DefaultRoleAssignmentsAnnotation>());
    }

    [Fact]
    public async Task Published_TheWorkerReachesServiceBusByIdentity_NeverByAConnectionString()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");

        var environment = await PublishedEnvironmentAsync(appHost, "functions");
        Assert.Equal("{servicebus.outputs.serviceBusHostName}", environment["servicebus__fullyQualifiedNamespace"]);
        Assert.DoesNotContain("servicebus", environment.Keys);
        Assert.DoesNotContain("ConnectionStrings__servicebus", environment.Keys);
    }

    [Fact]
    public async Task Published_KeycloakIsTheRealmImage_WithAGeneratedSecretAdminPassword()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");
        var keycloak = Resource(appHost, "keycloak");

        AssertBuiltFrom(keycloak, "dev/StarterApp.AppHost/Realms/Dockerfile");
        var environment = await PublishedEnvironmentAsync(appHost, "keycloak");
        Assert.Equal("{keycloak-admin-password.value}", environment["KC_BOOTSTRAP_ADMIN_PASSWORD"]);
        Assert.True(Assert.IsType<ParameterResource>(Resource(appHost, "keycloak-admin-password")).Secret);
    }

    [Fact]
    public async Task Published_TheApiIsBuiltFromItsOwnDockerfile()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");

        AssertBuiltFrom(Resource(appHost, "api"), "src/StarterApp.Api/Dockerfile");
        AssertBuiltFrom(Resource(appHost, "functions"), "src/StarterApp.Functions/Dockerfile");
    }

    [Fact]
    public async Task Published_TheVaultHoldsTheSessionKeyRingKey_AndOnlyTheApisIdentityMayWrapWithIt()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");
        var vault = Assert.IsType<AzureKeyVaultResource>(Resource(appHost, "keyvault"));

        var bicep = vault.GetBicepTemplateString();
        Assert.Contains("resource session_key_ring_key 'Microsoft.KeyVault/vaults/keys@", bicep, StringComparison.Ordinal);
        Assert.Contains("name: 'session-key-ring'", bicep, StringComparison.Ordinal);
        Assert.Contains("'wrapKey'", bicep, StringComparison.Ordinal);
        Assert.Contains("'unwrapKey'", bicep, StringComparison.Ordinal);
        Assert.Contains("output sessionKeyRingKeyUri string = session_key_ring_key.properties.keyUri", bicep, StringComparison.Ordinal);
        var assignment = Assert.Single(RoleAssignments(bicep));
        Assert.Contains($"'{KeyVaultCryptoServiceEncryptionUser}'", assignment, StringComparison.Ordinal);
        Assert.Contains("principalId: api_principal_id", assignment, StringComparison.Ordinal);
        Assert.Contains("scope: session_key_ring_key", assignment, StringComparison.Ordinal);
        AssertIsThePrincipalOf(appHost, vault.Parameters["api_principal_id"], "api-identity");

        Assert.Empty(vault.Annotations.OfType<DefaultRoleAssignmentsAnnotation>());
        Assert.DoesNotContain(appHost.Resources, resource => resource.Annotations.OfType<RoleAssignmentAnnotation>().Any(role => role.Target == vault));
        Assert.DoesNotContain(appHost.Resources.OfType<AzureProvisioningResource>().Where(resource => resource != vault),
            resource => resource.GetBicepTemplateString().Contains(KeyVaultCryptoServiceEncryptionUser, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Published_TheSessionKeyRingHasABlobContainerOfItsOwn_WhichTheApisIdentityMayWrite()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");
        var storage = Assert.IsType<AzureStorageResource>(Resource(appHost, "storage"));

        var bicep = storage.GetBicepTemplateString();
        Assert.Contains("name: 'session-key-ring'", bicep, StringComparison.Ordinal);
        var assignment = Assert.Single(RoleAssignments(bicep), role => role.Contains("scope: session_key_ring", StringComparison.Ordinal));
        Assert.Contains($"'{StorageBlobDataContributor}'", assignment, StringComparison.Ordinal);
        Assert.Contains("principalId: api_principal_id", assignment, StringComparison.Ordinal);
        AssertIsThePrincipalOf(appHost, storage.Parameters["api_principal_id"], "api-identity");
    }

    [Fact]
    public async Task Published_TheApiIsGivenTheKeyRingsBlobAndKey_AndTheWorkerNeither()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");

        var api = await PublishedEnvironmentAsync(appHost, "api");
        Assert.Equal("{storage.outputs.blobEndpoint}session-key-ring/keys.xml", api["Identity__Session__KeyRing__BlobUri"]);
        Assert.Equal("{keyvault.outputs.sessionKeyRingKeyUri}", api["Identity__Session__KeyRing__KeyVaultKeyUri"]);

        var functions = await PublishedEnvironmentAsync(appHost, "functions");
        Assert.DoesNotContain(functions.Keys, key => key.StartsWith("Identity__Session__KeyRing", StringComparison.Ordinal));
        Assert.DoesNotContain(functions.Values, value => value.Contains("keyvault", StringComparison.Ordinal) || value.Contains("session-key-ring", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Published_TheDatabaseHasNoPublicAccess_AndNoRuleOpeningItToAllOfAzureOrTheInternet()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");
        var postgres = Assert.IsType<AzurePostgresFlexibleServerResource>(Resource(appHost, "postgres"));

        var bicep = postgres.GetBicepTemplateString();
        Assert.Contains("publicNetworkAccess: 'Disabled'", bicep, StringComparison.Ordinal);
        foreach (var rule in Resources(bicep, "Microsoft.DBforPostgreSQL/flexibleServers/firewallRules"))
        {
            Assert.DoesNotContain("startIpAddress: '0.0.0.0'", rule, StringComparison.Ordinal);
            Assert.DoesNotContain("endIpAddress: '255.255.255.255'", rule, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Published_TheAppsReachTheDatabaseThroughAPrivateEndpoint_InTheEnvironmentsOwnNetwork()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");
        var postgres = Resource(appHost, "postgres");
        var network = Resource(appHost, "vnet");

        var endpoint = (AzureProvisioningResource)Resource(appHost, "private-endpoints-subnet-postgres-pe");
        var endpointBicep = endpoint.GetBicepTemplateString();
        Assert.Contains("'postgresqlServer'", endpointBicep, StringComparison.Ordinal);
        Assert.Equal("{postgres.outputs.id}", Expression(endpoint.Parameters["postgres_outputs_id"]));
        Assert.Equal("{vnet.outputs.private_endpoints_subnet_Id}", Expression(endpoint.Parameters["vnet_outputs_private_endpoints_subnet_id"]));
        Assert.Single(postgres.Annotations, annotation => annotation.GetType().Name == "PrivateEndpointTargetAnnotation");

        var zone = (AzureProvisioningResource)Resource(appHost, "privatelink-postgres-database-azure-com");
        Assert.Contains("name: 'privatelink.postgres.database.azure.com'", zone.GetBicepTemplateString(), StringComparison.Ordinal);
        Assert.Equal("{vnet.outputs.id}", Expression(zone.Parameters["vnet_outputs_id"]));

        var environment = (AzureProvisioningResource)Resource(appHost, "aca");
        Assert.Contains("infrastructureSubnetId: vnet_outputs_apps_subnet_id", environment.GetBicepTemplateString(), StringComparison.Ordinal);
        Assert.Equal("{vnet.outputs.apps_subnet_Id}", Expression(environment.Parameters["vnet_outputs_apps_subnet_id"]));
        Assert.IsAssignableFrom<AzureProvisioningResource>(network);
    }

    private static string Expression(object? parameter) => Assert.IsAssignableFrom<IManifestExpressionProvider>(parameter).ValueExpression;

    private static IEnumerable<string> Resources(string bicep, string type) =>
        bicep.Split("\nresource ", StringSplitOptions.None).Where(block => block.Contains($"'{type}@", StringComparison.Ordinal));

    private const string KeyVaultCryptoServiceEncryptionUser = "e147488a-f6f5-4113-8e2d-b22465e65bf6";
    private const string StorageBlobDataContributor = "ba92f5b4-2d11-453d-a403-e96b0029c9fe";

    private static IEnumerable<string> RoleAssignments(string bicep) =>
        bicep.Split("\nresource ", StringSplitOptions.None).Where(block => block.Contains("'Microsoft.Authorization/roleAssignments@", StringComparison.Ordinal));

    private static void AssertIsThePrincipalOf(IDistributedApplicationTestingBuilder appHost, object? parameter, string identity)
    {
        var output = Assert.IsType<BicepOutputReference>(parameter);
        Assert.Equal("principalId", output.Name);
        Assert.Same(Resource(appHost, identity), output.Resource);
    }

    // Off by default: the API trusts one issuer, the starterapp realm, as it always has.
    [Fact]
    public async Task Published_ByDefault_TheApiTrustsOneIssuer()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true");

        var environment = await PublishedEnvironmentAsync(appHost, "api");
        Assert.Contains("Identity__Authority", environment.Keys);
        Assert.Contains("Identity__Session__ClientId", environment.Keys);
        Assert.DoesNotContain(environment.Keys, key => key.StartsWith("Identity__Issuers__", StringComparison.Ordinal) || key == "Identity__DefaultIssuer");
    }

    [Fact]
    public async Task Publishing_TheSecondRealm_WithoutTheAcknowledgement_IsRefused_NamingBothRealms()
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => CreatePublishedAsync(acknowledged: null, "--Identity:SecondRealm=true"));

        var refusal = Assert.IsType<InvalidOperationException>(exception.GetBaseException());
        Assert.StartsWith("Refusing to publish", refusal.Message);
        Assert.Contains("starterapp and starterapp-customers", refusal.Message);
    }

    [Fact]
    public async Task Published_WithTheSecondRealm_TheApiTrustsEachRealmAsItsOwnIssuer_ThroughTheInternalName()
    {
        await using var appHost = await CreatePublishedAsync(acknowledged: "true", "--Identity:SecondRealm=true");

        var environment = await PublishedEnvironmentAsync(appHost, "api");
        Assert.Equal("starterapp", environment["Identity__DefaultIssuer"]);
        Assert.Equal(string.Empty, environment["Identity__Audience"]);
        foreach (var realm in new[] { "starterapp", "starterapp-customers" })
        {
            Assert.EndsWith($"/realms/{realm}/.well-known/openid-configuration", environment[$"Identity__Issuers__{realm}__MetadataAddress"]);
            Assert.EndsWith($"/realms/{realm}", environment[$"Identity__Issuers__{realm}__Authority"]);
            Assert.Contains($"Identity__Issuers__{realm}__Session__ClientId", environment.Keys);
        }
        Assert.DoesNotContain(environment.Keys, key => key is "Identity__Authority" or "Identity__MetadataAddress" or "Identity__Session__ClientId" or "Identity__Session__ClientSecret");
    }

    // Always passed, empty when unacknowledged, so a DEPLOY_ACK_DEV_IDP in the process environment cannot stand in for it.
    private static Task<IDistributedApplicationTestingBuilder> CreatePublishedAsync(string? acknowledged, params string[] settings) =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.StarterApp_AppHost>([.. PublishArguments, $"--{AcknowledgementSetting}={acknowledged}", .. settings]);

    private static IResource Resource(IDistributedApplicationTestingBuilder appHost, string name) =>
        appHost.Resources.Single(resource => resource.Name == name);

    private static async Task<Dictionary<string, string>> PublishedEnvironmentAsync(IDistributedApplicationTestingBuilder appHost, string resourceName)
    {
        var configuration = await ExecutionConfigurationBuilder.Create(Resource(appHost, resourceName))
            .WithEnvironmentVariablesConfig()
            .BuildAsync(new(DistributedApplicationOperation.Publish), NullLogger.Instance, CancellationToken.None);
        return configuration.EnvironmentVariables.ToDictionary();
    }

    private static void AssertBuiltFrom(IResource resource, string dockerfile)
    {
        var build = Assert.Single(resource.Annotations.OfType<DockerfileBuildAnnotation>());
        Assert.Equal(Path.Combine(TestPaths.RepoRoot, dockerfile), Path.GetFullPath(build.DockerfilePath));
    }

    // The customizations are callbacks the deployer runs; this runs them on a fresh resource in a throwaway infrastructure.
    private static TProvisionable Customized<TProvisionable, TAnnotation>(IResource resource, string identifier, Action<TAnnotation, AzureResourceInfrastructure, TProvisionable> apply)
        where TProvisionable : global::Azure.Provisioning.Primitives.ProvisionableResource
        where TAnnotation : IResourceAnnotation
    {
        var annotations = resource.Annotations.OfType<TAnnotation>().ToList();
        Assert.NotEmpty(annotations);
        TProvisionable? customized = null;
        var probe = new AzureProvisioningResource("probe", infrastructure =>
        {
            customized = (TProvisionable)Activator.CreateInstance(typeof(TProvisionable), identifier, null)!;
            infrastructure.Add(customized);
            foreach (var annotation in annotations)
                apply(annotation, infrastructure, customized);
        });
        probe.GetBicepTemplateString();
        return customized!;
    }
}
