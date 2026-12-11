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
    private const string AcknowledgementVariable = "DEPLOY_ACK_DEV_IDP";
    private static readonly string[] PublishArguments = ["--operation", "publish", "--publisher", "default"];

    [Fact]
    public async Task Publishing_WithoutTheDevIdentityProviderAcknowledgement_IsRefused()
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => CreatePublishedAsync(acknowledged: null));

        var refusal = Assert.IsType<InvalidOperationException>(exception.GetBaseException());
        Assert.StartsWith("Refusing to publish", refusal.Message);
        Assert.Contains("DEPLOY_ACK_DEV_IDP=true", refusal.Message);
    }

    [Fact]
    public async Task Publishing_WithAnAcknowledgementOtherThanTrue_IsRefused()
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => CreatePublishedAsync(acknowledged: "yes"));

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

    private static async Task<IDistributedApplicationTestingBuilder> CreatePublishedAsync(string? acknowledged, params string[] settings)
    {
        await AcknowledgementLock.WaitAsync();
        var previous = Environment.GetEnvironmentVariable(AcknowledgementVariable);
        Environment.SetEnvironmentVariable(AcknowledgementVariable, acknowledged);
        try
        {
            return await DistributedApplicationTestingBuilder.CreateAsync<Projects.StarterApp_AppHost>([.. PublishArguments, .. settings]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AcknowledgementVariable, previous);
            AcknowledgementLock.Release();
        }
    }

    private static readonly SemaphoreSlim AcknowledgementLock = new(1, 1);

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
