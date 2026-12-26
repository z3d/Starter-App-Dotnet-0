namespace StarterApp.Tests.Conventions;

public class ApiConventionTests : ConventionTestBase
{
    // === Endpoint Definitions ===

    [Fact]
    public void EndpointDefinitions_MustNotDependOnDbContext()
    {
        var endpointTypes = ApplicationTypes()
            .Where(t => t.GetInterfaces().Any(i => i.Name == "IEndpointDefinition") &&
                   t.IsClass && !t.IsAbstract);

        endpointTypes
            .MustConformTo(Convention.MustNotTakeADependencyOn(
                typeof(StarterApp.Application.Data.ApplicationDbContext),
                "Endpoints must dispatch through the mediator, not access DbContext directly"))
            .WithFailureAssertion(Assert.Fail);
    }

    [Fact]
    public void EndpointDefinitions_MustNotDependOnIDbConnection()
    {
        var endpointTypes = ApplicationTypes()
            .Where(t => t.GetInterfaces().Any(i => i.Name == "IEndpointDefinition") &&
                   t.IsClass && !t.IsAbstract);

        endpointTypes
            .MustConformTo(Convention.MustNotTakeADependencyOn(
                typeof(System.Data.IDbConnection),
                "Endpoints must dispatch through the mediator, not access IDbConnection directly"))
            .WithFailureAssertion(Assert.Fail);
    }

    [Fact]
    public void ApiRouteEndpoints_MustRequireAuthorization()
    {
        using var app = BuildEndpointMetadataApp();
        var failures = GetApiRouteEndpoints(app)
            .Where(endpoint => endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>() == null)
            .Select(endpoint => $"{FormatEndpoint(endpoint)} must call RequireAuthorization().")
            .ToList();

        Assert.True(failures.Count == 0,
            "API endpoint routes must require an authenticated JWT bearer identity:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void EveryRouteEndpoint_MustRequireAuthorizationOrBeAListedProbe()
    {
        // The fallback authorization policy already refuses anonymous calls to any endpoint that
        // forgot RequireAuthorization. This test keeps the AllowAnonymous list explicit, so a
        // route mapped outside /api/v1 cannot quietly opt out.
        using var app = BuildEndpointMetadataApp(includeProbes: true);
        var failures = new List<string>();

        foreach (var endpoint in GetAllRouteEndpoints(app))
        {
            var isAnonymous = endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() != null;
            var isAuthorized = endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>() != null;
            var path = endpoint.RoutePattern.RawText ?? string.Empty;

            if (isAnonymous && !AnonymousProbePaths.Contains(path))
                failures.Add($"{FormatEndpoint(endpoint)} calls AllowAnonymous but is not a listed probe path.");
            else if (!isAnonymous && !isAuthorized)
                failures.Add($"{FormatEndpoint(endpoint)} must call RequireAuthorization() or, for a probe, AllowAnonymous().");
        }

        Assert.True(failures.Count == 0,
            "Every route is either an authorized API endpoint or a listed anonymous probe:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void EveryRoute_IsUnderAPathTheApiAnswersItself_SoTheWebAppNeverTakesIt()
    {
        using var app = BuildEndpointMetadataApp(includeProbes: true);
        var failures = GetAllRouteEndpoints(app)
            .Where(endpoint => !StarterApp.Application.Infrastructure.WebApp.WebAppHosting.IsServerPath(new PathString("/" + (endpoint.RoutePattern.RawText ?? string.Empty).TrimStart('/'))))
            .Select(FormatEndpoint)
            .ToList();

        Assert.True(failures.Count == 0,
            "A route outside WebAppHosting.ServerPathPrefixes would be skipped by payload capture and shadowed by the web app's shell; add its prefix there:\n" + string.Join("\n", failures));
    }

    // The probes, the browser's error and event intake, and the browser session's sign-in, its issuers and sign-out, which all work before sign-in.
    private static readonly HashSet<string> AnonymousProbePaths = new(StringComparer.Ordinal)
    {
        "/health/liveness", "/health/readiness",
        StarterApp.Application.Infrastructure.ClientEvents.ClientEventIntake.Path,
        StarterApp.Application.Infrastructure.Identity.Session.BrowserSessionEndpoints.LoginPath,
        StarterApp.Application.Infrastructure.Identity.Session.BrowserSessionEndpoints.CallbackPath,
        StarterApp.Application.Infrastructure.Identity.Session.BrowserSessionEndpoints.LogoutPath,
        StarterApp.Application.Infrastructure.Identity.Session.BrowserSessionEndpoints.IssuersPath,
    };

    [Fact]
    public void ApiRouteEndpoints_MustRequireScope()
    {
        using var app = BuildEndpointMetadataApp();
        var failures = GetApiRouteEndpoints(app)
            .Where(endpoint => endpoint.Metadata.GetMetadata<ScopeRequiredMetadata>() == null)
            .Select(endpoint => $"{FormatEndpoint(endpoint)} must call RequireScope(\"...\").")
            .ToList();

        Assert.True(failures.Count == 0,
            "API endpoint routes must declare the required token scope:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ApiAuditActionOverrides_MustUseTheTaxonomy()
    {
        using var app = BuildEndpointMetadataApp();
        var failures = GetApiRouteEndpoints(app)
            .Select(endpoint => (Endpoint: endpoint, Metadata: endpoint.Metadata.GetMetadata<AuditActionMetadata>()))
            .Where(x => x.Metadata is not null && !AuditAction.All.Contains(x.Metadata.Action))
            .Select(x => $"{FormatEndpoint(x.Endpoint)} overrides the audit action with '{x.Metadata!.Action}', which is outside the taxonomy.")
            .ToList();

        Assert.True(failures.Count == 0,
            "WithAuditAction overrides must use the AuditAction taxonomy (Create/Read/Update/Delete/StatusChange) " +
            "so audit rows stay queryable by a closed vocabulary:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ApiWriteEndpoints_MustBeSecuredBy2Fa()
    {
        using var app = BuildEndpointMetadataApp();
        var failures = GetApiRouteEndpoints(app)
            .Where(IsWriteEndpoint)
            .Where(endpoint => endpoint.Metadata.GetMetadata<TwoFactorRequiredMetadata>() == null)
            .Select(endpoint => $"{FormatEndpoint(endpoint)} must call SecuredBy2Fa().")
            .ToList();

        Assert.True(failures.Count == 0,
            "API write routes must require an amr claim proving two-factor authentication:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ApiRouteEndpoints_MustBindACancellationToken()
    {
        // Without a CancellationToken parameter, minimal-API binding hands CancellationToken.None
        // to the whole downstream chain (mediator, EF, Dapper, retry policies): a disconnected
        // client cannot abort anything, stacked retries keep burning pooled connections for dead
        // requests, and the OperationCanceledException -> 499 mapping is unreachable.
        using var app = BuildEndpointMetadataApp();
        var failures = GetApiRouteEndpoints(app)
            .Where(endpoint =>
            {
                var handler = endpoint.Metadata.GetMetadata<MethodInfo>();
                return handler == null ||
                    handler.GetParameters().All(parameter => parameter.ParameterType != typeof(CancellationToken));
            })
            .Select(endpoint => $"{FormatEndpoint(endpoint)} must inject a CancellationToken and forward it to mediator.SendAsync.")
            .ToList();

        Assert.True(failures.Count == 0,
            "API route handlers must bind the request CancellationToken so client aborts propagate downstream:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ClaimsPrincipal_MustOnlyBeReadByIdentityInfrastructure()
    {
        // JwtIdentityMiddleware is the single writer that projects validated claims onto
        // ICurrentUser; everything else reads the abstraction. Reading the principal any other
        // way bypasses that boundary and couples business code to one IdP's claim shapes.
        // `context.User.FindFirstValue("tid")` never mentions ClaimsPrincipal in IL: the getter
        // belongs to HttpContext and FindFirstValue to PrincipalExtensions, so both are listed.
        // GetTokenAsync is the door to the raw bearer token.
        var claimsPrincipalFailures = ApplicationTypes()
            .Where(t => t.IsClass && !IsCompilerGenerated(t) && !IsIdentityInfrastructure(t))
            .SelectMany(type => GetAllMethodsIncludingStateMachines(type)
                .SelectMany(method => PrincipalAccessTypes
                    .Where(typeName => IlReferencesType(method, typeName))
                    .Select(typeName => $"{type.FullName} references {typeName} directly."))
                .Concat(GetAllMethodsIncludingStateMachines(type)
                    .Where(method => IlReferencesMember(method, "HttpContext", "get_User"))
                    .Select(_ => $"{type.FullName} reads HttpContext.User directly."))
                .Concat(GetAllMethodsIncludingStateMachines(type)
                    .Where(method => IlReferencesMember(method, "AuthenticationHttpContextExtensions", "GetTokenAsync"))
                    .Select(_ => $"{type.FullName} reads the raw bearer token through GetTokenAsync.")))
            .Distinct()
            .ToList();

        // The retired gateway header contract must not resurface outside the identity layer.
        var legacyHeaderLiteralFailures = ApplicationTypes()
            .Where(t => t.IsClass && !IsCompilerGenerated(t) && !IsIdentityInfrastructure(t))
            .SelectMany(type => ExtractStringLiterals(type)
                .Where(IsGatewayIdentityHeaderLiteral)
                .Select(literal => $"{type.FullName} embeds retired gateway identity header literal '{FormatHeaderLiteral(literal)}'."))
            .ToList();

        // The raw bearer token is the other door around ICurrentUser: Request.Headers.Authorization,
        // the HeaderNames.Authorization constant, or the literal. The composition root is exempt
        // from the literal clause only — its CORS allow-list names the request header without
        // reading it — and still fails on an actual header read.
        var authorizationHeaderFailures = ApplicationTypes()
            .Where(t => t.IsClass && !IsCompilerGenerated(t) && !IsIdentityInfrastructure(t))
            .Where(type =>
                GetAllMethodsIncludingStateMachines(type).Any(method =>
                    IlReferencesMember(method, "IHeaderDictionary", "get_Authorization") ||
                    IlReferencesMember(method, "HeaderNames", "Authorization")) ||
                (!IsCompositionRoot(type) &&
                 ExtractStringLiterals(type).Any(literal => string.Equals(literal, "Authorization", StringComparison.OrdinalIgnoreCase))))
            .Select(type => $"{type.FullName} reads the raw Authorization header.")
            .ToList();

        var failures = claimsPrincipalFailures
            .Concat(legacyHeaderLiteralFailures)
            .Concat(authorizationHeaderFailures)
            .OrderBy(message => message, StringComparer.Ordinal)
            .ToList();

        Assert.True(failures.Count == 0,
            "Production code must read identity only through ICurrentUser, never raw claims or headers:\n" + string.Join("\n", failures));
    }

    // === Validator Conventions ===

    [Fact]
    public void Validators_MustNotDependOnDbContext()
    {
        var validatorTypes = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.GetInterfaces().Any(i =>
                       i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValidator<>)));

        validatorTypes
            .MustConformTo(Convention.MustNotTakeADependencyOn(
                typeof(StarterApp.Application.Data.ApplicationDbContext),
                "Validators must be pure - no database access"))
            .WithFailureAssertion(Assert.Fail);
    }

    [Fact]
    public void Validators_MustNotDependOnIDbConnection()
    {
        var validatorTypes = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.GetInterfaces().Any(i =>
                       i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValidator<>)));

        validatorTypes
            .MustConformTo(Convention.MustNotTakeADependencyOn(
                typeof(System.Data.IDbConnection),
                "Validators must be pure - no database access"))
            .WithFailureAssertion(Assert.Fail);
    }

    // === DTO Conventions ===

    [Fact]
    public void DTOs_MustNotHaveBehavior()
    {
        var dtoTypes = GetApiContractTypes()
            .Where(t => t.Name.EndsWith("Dto") || t.Name.EndsWith("ReadModel"));

        dtoTypes
            .MustConformTo(new MustNotHaveInstanceMethodsConvention())
            .WithFailureAssertion(Assert.Fail);
    }

    [Fact]
    public void ApiContracts_MustHavePublicParameterlessConstructors()
    {
        var failures = GetApiContractTypes()
            .Where(t => t.GetConstructor(Type.EmptyTypes)?.IsPublic != true)
            .Select(t => $"{t.FullName} must expose a public parameterless constructor for JSON binding/serialization.")
            .ToList();

        Assert.True(failures.Count == 0,
            "API contracts must be simple serializable shapes:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ApiContracts_MustHavePublicSetters()
    {
        var failures = GetApiContractTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.GetIndexParameters().Length == 0)
                .Where(p => p.SetMethod?.IsPublic != true)
                .Select(p => $"{t.FullName}.{p.Name} must have a public setter for JSON binding/serialization."))
            .ToList();

        Assert.True(failures.Count == 0,
            "API contract properties must be writable by serializers/model binding:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ApiContracts_MustUseMaterializedCollectionProperties()
    {
        var failures = GetApiContractTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.GetIndexParameters().Length == 0)
                .Where(p => IsEnumerableButNotString(p.PropertyType))
                .Where(p => !IsMaterializedCollectionType(p.PropertyType))
                .Select(p => $"{t.FullName}.{p.Name} is {FormatTypeName(p.PropertyType)}. Use a materialized collection type such as List<T> so responses cannot expose lazy/deferred enumerables."))
            .ToList();

        Assert.True(failures.Count == 0,
            "API contract collection properties must be eager/materialized:\n" + string.Join("\n", failures));
    }

    // === Mapper Conventions ===

    [Fact]
    public void Mappers_ShouldBeStaticClasses()
    {
        var mapperTypes = ApplicationTypes()
            .Where(t => t.Name.EndsWith("Mapper") &&
                   t.IsClass && !IsCompilerGenerated(t));

        mapperTypes
            .MustConformTo(new MustBeStaticClassConvention())
            .WithFailureAssertion(Assert.Fail);
    }

    // === Handler Conventions ===

    [Fact]
    public void Handlers_MustNotDependOnIMediator()
    {
        var handlerTypes = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   (t.Name.EndsWith("CommandHandler") || t.Name.EndsWith("QueryHandler")) &&
                   !IsCompilerGenerated(t));

        handlerTypes
            .MustConformTo(Convention.MustNotTakeADependencyOn(
                typeof(IMediator),
                "Handlers must not dispatch to other handlers via IMediator - call services directly"))
            .WithFailureAssertion(Assert.Fail);
    }

    // === DateTimeOffset Enforcement ===

    [Fact]
    public void ApiTypes_MustUseDateTimeOffsetNotDateTime()
    {
        var apiTypes = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract && !IsCompilerGenerated(t) &&
                   (t.Name.EndsWith("Dto") || t.Name.EndsWith("ReadModel") ||
                    t.Name.EndsWith("Command") || t.Name.EndsWith("Query") ||
                    t.Name == "OutboxMessage"));

        apiTypes
            .MustConformTo(new MustNotUseDateTimePropertiesConvention())
            .WithFailureAssertion(Assert.Fail);
    }

    // === Domain Layer Isolation ===

    [Fact]
    public void DomainTypes_MustNotDependOnApiAssembly()
    {
        var domainTypes = new[] { SharedKernelAssembly, DomainAssembly }.OfType<Assembly>()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && !IsCompilerGenerated(t));

        domainTypes
            .MustConformTo(new MustNotReferenceAssemblyConvention(ApplicationAssembly))
            .WithFailureAssertion(Assert.Fail);

        domainTypes
            .MustConformTo(new MustNotReferenceAssemblyConvention(HostAssembly))
            .WithFailureAssertion(Assert.Fail);
    }

    [Fact]
    public void DomainAssembly_MustNotReferenceThirdPartyAssemblies()
    {
        var allowedNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "System",
            "netstandard"
        };

        var failures = new[] { SharedKernelAssembly, DomainAssembly }.OfType<Assembly>()
            .SelectMany(assembly => assembly.GetReferencedAssemblies())
            .Select(assemblyName => assemblyName.Name ?? string.Empty)
            .Where(name => !allowedNames.Contains(name))
            .Where(name => name != SharedKernelAssembly.GetName().Name)
            .Where(name => !name.StartsWith("System.", StringComparison.Ordinal))
            .Where(name => !name.StartsWith("Microsoft.", StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        Assert.True(failures.Count == 0,
            "The shared kernel and the domain assembly must stay free of third-party and application-layer dependencies:\n" +
            string.Join("\n", failures));
    }

    // === Custom Convention Specifications ===

    private static IEnumerable<Type> GetApiContractTypes()
    {
        return ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract && !IsCompilerGenerated(t))
            .Where(t =>
                t.Name.EndsWith("Dto") ||
                t.Name.EndsWith("ReadModel") ||
                t.Name.StartsWith("PagedResponse", StringComparison.Ordinal));
    }

    private static bool IsEnumerableButNotString(Type type)
    {
        return type != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(type);
    }

    private static bool IsMaterializedCollectionType(Type type)
    {
        if (type.IsArray)
            return true;

        if (type.IsInterface || type.IsAbstract)
            return false;

        return typeof(System.Collections.IEnumerable).IsAssignableFrom(type);
    }

    private static string FormatTypeName(Type type)
    {
        if (!type.IsGenericType)
            return type.Name;

        var name = type.Name[..type.Name.IndexOf('`')];
        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(FormatTypeName))}>";
    }

    private static bool IsCompositionRoot(Type type)
    {
        return type == typeof(StarterApp.Application.Infrastructure.ServiceCollectionExtensions);
    }

    private static bool IsIdentityInfrastructure(Type type)
    {
        return type.Namespace?.StartsWith("StarterApp.Application.Infrastructure.Identity", StringComparison.Ordinal) == true;
    }

    private static bool IsGatewayIdentityHeaderLiteral(string literal)
    {
        return literal.Contains("X-Authenticated-", StringComparison.Ordinal) ||
               literal.Contains("X-Gateway-Assertion", StringComparison.Ordinal);
    }

    private static string FormatHeaderLiteral(string literal)
    {
        return literal.Length <= 80 ? literal : literal[..77] + "...";
    }

    private static readonly string[] PrincipalAccessTypes =
    [
        "ClaimsPrincipal", "ClaimsIdentity", "PrincipalExtensions", "IPrincipal", "IIdentity", "IHttpContextAccessor",
    ];

    [Fact]
    public void EveryPost_TakesAnIdempotencyKey_OrSaysWhatDoingItTwiceComesTo()
    {
        using var app = BuildEndpointMetadataApp(includeProbes: true);
        var keyless = PostsTakingNoKey(GetAllRouteEndpoints(app));
        var unexplained = keyless.Where(route => !PostsWithoutAKey.Reasons.ContainsKey(route)).ToList();

        Assert.True(unexplained.Count == 0,
            "The same POST is sent again when its answer is lost. Take the key ([FromHeader(Name = \"Idempotency-Key\")], kept as CreateOrderCommand keeps it), or name the route in PostsWithoutAKey with what doing it twice comes to:\n" + string.Join("\n", unexplained));
        Assert.Empty(PostsWithoutAKey.Reasons.Keys.Except(keyless));
    }

    [Fact]
    public void APostThatTakesNoKey_IsSeen_AndOneThatTakesIt_IsNot()
    {
        using var app = WebApplication.CreateBuilder().Build();
        app.MapPost("/pay", (int amount) => amount);
        app.MapPost("/pay-once", (int amount, [FromHeader(Name = "Idempotency-Key")] string? key) => $"{key} {amount}");
        app.MapPost("/pay-other", (int amount, [FromHeader(Name = "X-Key")] string? key) => $"{key} {amount}");
        app.MapPut("/set", (int amount) => amount);

        Assert.Equal(["/pay", "/pay-other"], PostsTakingNoKey(GetAllRouteEndpoints(app)));
    }

    private static List<string> PostsTakingNoKey(IEnumerable<RouteEndpoint> endpoints) =>
        endpoints
            .Where(endpoint => endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("POST") == true)
            .Where(endpoint => endpoint.Metadata.GetMetadata<MethodInfo>()?.GetParameters()
                .Any(parameter => parameter.GetCustomAttribute<FromHeaderAttribute>()?.Name == "Idempotency-Key") != true)
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText!.Trim('/'))
            .Order(StringComparer.Ordinal)
            .ToList();

    internal static WebApplication BuildEndpointMetadataApp(bool includeProbes = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Services.AddSingleton<IMediator, EndpointMetadataMediator>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddHealthChecks();
        var app = builder.Build();
        app.MapApiEndpoints();
        if (includeProbes)
        {
            app.MapProbeEndpoints();
            StarterApp.Application.Infrastructure.ClientEvents.ClientEventIntake.MapClientEventIntake(app);
            StarterApp.Application.Infrastructure.Identity.Session.BrowserSessionEndpoints.MapBrowserSessionEndpoints(app);
        }
        return app;
    }

    private static IReadOnlyList<RouteEndpoint> GetAllRouteEndpoints(WebApplication app)
    {
        var endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToList();

        Assert.NotEmpty(endpoints);
        return endpoints;
    }

    private static IReadOnlyList<RouteEndpoint> GetApiRouteEndpoints(WebApplication app)
    {
        var endpoints = GetAllRouteEndpoints(app)
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/v1", StringComparison.Ordinal) == true)
            .ToList();

        Assert.NotEmpty(endpoints);
        return endpoints;
    }

    private static string FormatEndpoint(RouteEndpoint endpoint)
    {
        var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"];
        return $"{string.Join(",", methods)} {endpoint.RoutePattern.RawText}";
    }

    private static bool IsWriteEndpoint(RouteEndpoint endpoint)
    {
        var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
        return methods.Count == 0 || methods.Any(method => !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method));
    }

    private sealed class EndpointMetadataMediator : IMediator
    {
        public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("Endpoint metadata convention tests never invoke handlers.");
        }
    }

    private class MustNotUseDateTimePropertiesConvention : ConventionSpecification
    {
        protected override string FailureMessage => "must use DateTimeOffset instead of DateTime for all timestamp properties";

        public override ConventionResult IsSatisfiedBy(Type type)
        {
            var dateTimeProperties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType == typeof(DateTime) || p.PropertyType == typeof(DateTime?))
                .ToList();

            return dateTimeProperties.Count == 0
                ? ConventionResult.Satisfied(type.FullName!)
                : ConventionResult.NotSatisfied(type.FullName!,
                    $"{type.Name} uses DateTime on: {string.Join(", ", dateTimeProperties.Select(p => p.Name))}. Use DateTimeOffset instead.");
        }
    }

    private class MustNotHaveInstanceMethodsConvention : ConventionSpecification
    {
        protected override string FailureMessage => "must not have instance methods (DTOs should be plain data carriers)";

        public override ConventionResult IsSatisfiedBy(Type type)
        {
            var instanceMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName) // exclude property getters/setters
                .Where(m => m.DeclaringType == type) // exclude inherited
                .ToList();

            return instanceMethods.Count == 0
                ? ConventionResult.Satisfied(type.FullName!)
                : ConventionResult.NotSatisfied(type.FullName!,
                    $"{type.Name} has instance methods: {string.Join(", ", instanceMethods.Select(m => m.Name))}. DTOs should be plain data carriers.");
        }
    }

    private class MustBeStaticClassConvention : ConventionSpecification
    {
        protected override string FailureMessage => "must be a static class";

        public override ConventionResult IsSatisfiedBy(Type type)
        {
            return type.IsAbstract && type.IsSealed // C# static classes are abstract + sealed
                ? ConventionResult.Satisfied(type.FullName!)
                : ConventionResult.NotSatisfied(type.FullName!,
                    $"{type.Name} must be a static class (mappers should have no instance state)");
        }
    }

    private class MustNotReferenceAssemblyConvention : ConventionSpecification
    {
        private readonly Assembly _forbiddenAssembly;

        public MustNotReferenceAssemblyConvention(Assembly forbiddenAssembly)
        {
            _forbiddenAssembly = forbiddenAssembly;
        }

        protected override string FailureMessage => $"must not reference {_forbiddenAssembly.GetName().Name}";

        public override ConventionResult IsSatisfiedBy(Type type)
        {
            var referencedAssemblies = type.Assembly.GetReferencedAssemblies();
            var references = referencedAssemblies.Any(a => a.FullName == _forbiddenAssembly.GetName().FullName);

            return !references
                ? ConventionResult.Satisfied(type.FullName!)
                : ConventionResult.NotSatisfied(type.FullName!,
                    $"{type.Name}'s assembly references {_forbiddenAssembly.GetName().Name} - domain layer must remain independent");
        }
    }
}
