using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Http.Resilience;
using Npgsql;
using StarterApp.Application.Infrastructure.HealthChecks;
using StarterApp.Application.Infrastructure.Identity.Session;
using StarterApp.Application.Infrastructure.Outbox;
using StarterApp.Application.Infrastructure.Upstream;
using StarterApp.ServiceDefaults;

namespace StarterApp.Application.Infrastructure;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApiProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                var exception = context.HttpContext.Features
                    .Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()
                    ?.Error;

                switch (exception)
                {
                    case ValidationException validationException:
                        context.ProblemDetails.Extensions["errors"] = validationException.Errors
                            .GroupBy(error => error.PropertyName)
                            .ToDictionary(
                                group => group.Key,
                                group => group.Select(error => error.ErrorMessage).ToArray(),
                                StringComparer.Ordinal);
                        break;
                    // Only these are written for the caller; any other message may name a table or a bug.
                    case DomainRuleException or EntityNotFoundException:
                        context.ProblemDetails.Detail = exception.Message;
                        break;
                    case Upstream.UpstreamServiceException { IsPermanent: false } upstream:
                        context.ProblemDetails.Detail = context.HttpContext.RequestServices?.GetService<IHostEnvironment>()?.IsDevelopment() == true
                            ? upstream.Message
                            : "An outside service is not answering. Try again shortly.";
                        break;
                    case Assistant.AssistantUnavailableException assistantUnavailable:
                        context.ProblemDetails.Title = assistantUnavailable.Title;
                        context.ProblemDetails.Detail = assistantUnavailable.Message;
                        break;
                }
            };
        });

        return services;
    }

    public static IServiceCollection AddApiOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, context, cancellationToken) =>
            {
                document.Info.Title = "Starter App API";
                document.Info.Version = "v1";
                document.Info.Description = "A sample API for the Starter App built with .NET 10 Minimal APIs";
                document.Info.Contact = new() { Name = "Starter App Team" };

                JwtIdentityOpenApi.ApplySecuritySchemes(document);
                return Task.CompletedTask;
            });
            options.AddOperationTransformer((operation, context, cancellationToken) =>
            {
                JwtIdentityOpenApi.ApplyAnonymousAccess(operation, context);
                return Task.CompletedTask;
            });
        });

        return services;
    }

    public static IServiceCollection AddPersistence(this IServiceCollection services, string connectionString)
    {
        // A handler that opens its own transaction must run it inside CreateExecutionStrategy().ExecuteAsync. Otherwise the first transient fault throws.
        services.TryAddScoped<OwnerPolicyEvaluationTracker>();
        services.AddScoped<OwnerAuthorizationWriteGuard>();
        services.TryAddSingleton<TimeProvider>(DatabasePrecisionTimeProvider.Instance);

        // One data source per process, so the managed identity password provider is set up once.
        services.AddDatabaseDataSource(connectionString);
        services.AddDbContext<ApplicationDbContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>(), postgres =>
                postgres.EnableRetryOnFailure(maxRetryCount: 6, maxRetryDelay: TimeSpan.FromSeconds(30), errorCodesToAdd: null))
                   .EnableSensitiveDataLogging(false)
                   .AddInterceptors(
                       new Tenancy.TenantConnectionInterceptor(provider.GetService<ICurrentUser>()),
                       new DomainEventsInterceptor(provider.GetRequiredService<TimeProvider>()),
                       provider.GetRequiredService<OwnerAuthorizationWriteGuard>()));

        // Transient, not scoped. Npgsql cannot run two queries on one connection at the same time.
        services.AddTransient<System.Data.IDbConnection>(provider =>
            Tenancy.TenantDbConnection.Create(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetService<ICurrentUser>()));

        return services;
    }

    internal static readonly string[] ExposedResponseHeaders = ["WWW-Authenticate", "X-Correlation-ID", "Retry-After", "X-Client-Reload", "X-Service-Notice"];

    public static IServiceCollection AddApiCors(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                if (environment.IsDevelopment())
                    policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader();
                else
                    policy.WithOrigins(configuration.GetSection("AllowedOrigins").Get<string[]>() ?? Array.Empty<string>())
                          .WithMethods("GET", "POST", "PUT", "DELETE")
                          // Without X-Correlation-ID in this list, a browser cannot send its own correlation id.
                          .WithHeaders("Authorization", "Content-Type", "X-Correlation-ID", "X-Client-Build");

                // A browser hides custom response headers from cross-origin scripts unless they are listed here.
                policy.WithExposedHeaders(ExposedResponseHeaders);
            });
        });

        return services;
    }

    public static IServiceCollection AddJwtIdentity(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddOptions<JwtIdentityOptions>()
            .Bind(configuration.GetSection(JwtIdentityOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(options => IsDevelopmentLike(environment) || !string.IsNullOrWhiteSpace(options.Authority),
                "Identity:Authority is required outside Development or Testing environments.")
            .Validate(options => IsDevelopmentLike(environment) || options.RequireHttpsMetadata,
                "Identity:RequireHttpsMetadata=false is only allowed in Development or Testing environments.")
            .Validate(AuthorityIsWellFormed,
                "Identity:Authority must be an absolute http(s) URI, and https unless Identity:RequireHttpsMetadata is false.")
            .Validate(HasNoPlaceholder,
                "An Identity setting still holds a REPLACE-ME placeholder; set it as an app setting before starting.")
            .ValidateOnStart();

        // Tokens are validated locally. Never add a token introspection call here.
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<Microsoft.Extensions.Options.IOptions<JwtIdentityOptions>>((bearer, identityOptions) =>
            {
                var identity = identityOptions.Value;
                if (!string.IsNullOrWhiteSpace(identity.Authority))
                    bearer.Authority = identity.Authority;
                if (!string.IsNullOrWhiteSpace(identity.MetadataAddress))
                {
                    bearer.MetadataAddress = identity.MetadataAddress;
                    // The discovery document fetched from the internal hostname still names the public issuer.
                    bearer.TokenValidationParameters.ValidIssuer = identity.Authority;
                }
                bearer.RequireHttpsMetadata = identity.RequireHttpsMetadata;
                // Without this, the handler renames sub, tid, scope and amr, and JwtIdentityMiddleware cannot find them.
                bearer.MapInboundClaims = false;
                // Not saving the token stops GetTokenAsync("access_token") from handing it back to application code.
                bearer.SaveToken = false;
                bearer.TokenValidationParameters.ValidAlgorithms = JwtIdentityOptions.AllowedSigningAlgorithms;
                bearer.TokenValidationParameters.ValidateAudience = true;
                bearer.TokenValidationParameters.ValidAudience = identity.Audience;
                bearer.TokenValidationParameters.ValidateIssuer = true;
                bearer.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(identity.ClockSkewSeconds);
                bearer.TokenValidationParameters.NameClaimType = "sub";
                bearer.Events ??= new JwtBearerEvents();
                bearer.Events.OnAuthenticationFailed = IdentityProviderOutage.OnAuthenticationFailed;
                bearer.Events.OnChallenge = IdentityProviderOutage.OnChallenge;
            });

        // Catches a route mapped outside /api/v1, which the convention tests cannot see.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        services.AddCallerIdentity();
        services.AddBrowserSessions(configuration, environment);

        return services;
    }

    private static IServiceCollection AddBrowserSessions(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddOptions<Identity.Session.BrowserSessionOptions>()
            .BindConfiguration(Identity.Session.BrowserSessionOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(options => !options.Enabled || Uri.TryCreate(options.WebOrigin, UriKind.Absolute, out var origin) && origin.AbsolutePath == "/"
                    && (origin.Scheme == Uri.UriSchemeHttps || (IsDevelopmentLike(environment) && origin.IsLoopback)),
                "Identity:Session:WebOrigin must be the web app's origin (https, or http on this machine in Development) when Identity:Session:ClientId is set.")
            .Validate(options => !options.Enabled || options.Scopes.Contains("openid", StringComparer.Ordinal),
                "Identity:Session:Scope must include openid.")
            .Validate(options => !options.Enabled || IsDevelopmentLike(environment) || !string.IsNullOrWhiteSpace(options.KeyRing.BlobUri),
                "Identity:Session:KeyRing:BlobUri is required outside Development or Testing when Identity:Session:ClientId is set: the key ring that encrypts the sessions must be shared by every replica and survive a restart.")
            .Validate(options => !options.Enabled || IsDevelopmentLike(environment) || !string.IsNullOrWhiteSpace(options.KeyRing.KeyVaultKeyUri),
                "Identity:Session:KeyRing:KeyVaultKeyUri is required outside Development or Testing when Identity:Session:ClientId is set: the key ring that encrypts the sessions must itself be encrypted by a key the application cannot export.")
            .Validate(options => string.IsNullOrWhiteSpace(options.KeyRing.BlobUri) || Identity.Session.BrowserSessionKeyRing.IsHttpsAddress(options.KeyRing.BlobUri),
                "Identity:Session:KeyRing:BlobUri must be the https address of the key ring's blob, with no SAS or other query string.")
            .Validate(options => string.IsNullOrWhiteSpace(options.KeyRing.KeyVaultKeyUri) || Identity.Session.BrowserSessionKeyRing.IsHttpsAddress(options.KeyRing.KeyVaultKeyUri),
                "Identity:Session:KeyRing:KeyVaultKeyUri must be the https identifier of the Key Vault key, such as https://<vault>.vault.azure.net/keys/<name>.")
            .Validate(HasNoPlaceholder,
                "An Identity:Session setting still holds a REPLACE-ME placeholder; set it as an app setting before starting.")
            .ValidateOnStart();
        services.AddBrowserSessionKeyRing(configuration);
        services.AddKeyedSingleton<Microsoft.Extensions.Caching.Distributed.IDistributedCache>(Identity.Session.BrowserSessionStore.CacheServiceKey, (provider, _) =>
            Identity.Session.BrowserSessionStore.CreatePostgresCache(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<Identity.Session.BrowserSessionStore>();
        services.AddSingleton<Identity.Session.IdentityProviderClient>();
        // Each token call spends a grant: a code once, a rotated refresh token once.
        services.AddOutboundHttpClient(Identity.Session.IdentityProviderClient.HttpClientName, options => options.Retry.DisableForUnsafeHttpMethods());
        return services;
    }

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<RateLimitingOptions>()
            .BindConfiguration(RateLimitingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                var key = ResolveRateLimitPartitionKey(httpContext);
                var limits = httpContext.RequestServices
                    .GetRequiredService<Microsoft.Extensions.Options.IOptions<RateLimitingOptions>>().Value;

                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limits.PermitLimit,
                    Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = limits.QueueLimit
                });
            });

            options.AddPolicy(ClientEvents.ClientEventIntake.RateLimitPolicy, httpContext =>
            {
                var limits = httpContext.RequestServices
                    .GetRequiredService<Microsoft.Extensions.Options.IOptions<RateLimitingOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(
                    $"client-events:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limits.ClientEventsPermitLimit,
                        Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                        QueueLimit = 0
                    });
            });

            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (rejection, _) =>
            {
                if (rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    rejection.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                return ValueTask.CompletedTask;
            };
        });

        return services;
    }

    // Partitioned by the verified identity so one tenant cannot starve another. Anonymous callers are partitioned by client IP.
    internal static string ResolveRateLimitPartitionKey(HttpContext httpContext)
    {
        var currentUser = httpContext.RequestServices.GetService<ICurrentUser>();
        return currentUser is { IsAuthenticated: true }
            ? $"identity:{currentUser.TenantId}:{currentUser.Subject}"
            : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
    }

    // Checked at start-up. Otherwise a malformed authority only shows up when the bearer handler builds its metadata address.
    internal static bool AuthorityIsWellFormed(JwtIdentityOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Authority))
            return true;

        if (!Uri.TryCreate(options.Authority, UriKind.Absolute, out var authority))
            return false;

        if (authority.Scheme == Uri.UriSchemeHttps)
            return true;

        return authority.Scheme == Uri.UriSchemeHttp && !options.RequireHttpsMetadata;
    }

    // A placeholder value passes the URI and Required checks, then fails on the first token and looks like a client error.
    internal static bool HasNoPlaceholder(JwtIdentityOptions options)
    {
        return !IsPlaceholder(options.Authority) && !IsPlaceholder(options.MetadataAddress) && !IsPlaceholder(options.Audience);

        static bool IsPlaceholder(string? value) =>
            value is not null && value.Contains("REPLACE-ME", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool HasNoPlaceholder(Identity.Session.BrowserSessionOptions options) =>
        new[] { options.ClientId, options.ClientSecret, options.WebOrigin, options.Audience, options.Organization, options.KeyRing.BlobUri, options.KeyRing.KeyVaultKeyUri }
            .All(value => value is null || !value.Contains("REPLACE-ME", StringComparison.OrdinalIgnoreCase));

    private static bool IsDevelopmentLike(IHostEnvironment environment)
    {
        return environment.IsDevelopment() ||
            environment.EnvironmentName == "Testing";
    }

    // /health/readiness runs the checks tagged "ready". Only the database and its schema fail it: the API serves through the others being down, so they degrade.
    public static IServiceCollection AddApiHealthChecks(this IServiceCollection services, IConfiguration configuration)
    {
        var healthChecks = services.AddHealthChecks()
            .AddCheck<DatabaseReadinessHealthCheck>("database", tags: ["ready"]);

        services.AddSingleton<DatabaseSchemaHealthCheck>();
        healthChecks.AddCheck<DatabaseSchemaHealthCheck>("database-schema", tags: ["ready"]);
        healthChecks.AddCheck<BrowserSessionCleanupHealthCheck>("browser-session-cleanup", failureStatus: HealthStatus.Degraded, tags: ["ready"]);

        // The in-memory cache is per process. Checking it would hide a missing Redis.
        if (!string.IsNullOrEmpty(configuration.GetConnectionString("redis")))
            healthChecks.AddCheck<DistributedCacheHealthCheck>("distributed-cache", failureStatus: HealthStatus.Degraded, tags: ["ready"]);

        if (!string.IsNullOrEmpty(configuration.GetConnectionString("servicebus")))
            healthChecks.AddCheck<ServiceBusHealthCheck>("servicebus", failureStatus: HealthStatus.Degraded, tags: ["ready"]);

        if (StarterApp.ServiceDefaults.Payloads.PayloadArchiveConfiguration.IsConfigured(configuration))
        {
            // AddCheck<T> on its own creates a new instance on every run. Registering the type makes HealthCheckService reuse one.
            services.AddSingleton<PayloadArchiveHealthCheck>();
            healthChecks.AddCheck<PayloadArchiveHealthCheck>("payload-archive", failureStatus: HealthStatus.Degraded, tags: ["ready"]);
        }

        return services;
    }

    public static IServiceCollection AddServiceBusPublisher(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString("servicebus");
        if (string.IsNullOrEmpty(connectionString))
        {
            // Outside development, a missing connection string would start up healthy and pile up outbox rows forever.
            if (!IsDevelopmentLike(environment))
                throw new InvalidOperationException(
                    "ConnectionStrings:servicebus is required outside Development/Testing environments. " +
                    "Domain events would silently stop publishing; configure the Service Bus connection string.");

            return services;
        }

        services.AddOptions<OutboxProcessorOptions>()
            .Bind(configuration.GetSection("OutboxProcessor"))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var options = new OutboxProcessorOptions();
        configuration.GetSection("OutboxProcessor").Bind(options);

        services.AddSingleton(_ => AzureClientAuthentication.CreateServiceBusClient(connectionString));
        services.AddSingleton(provider =>
            provider.GetRequiredService<ServiceBusClient>().CreateSender(options.TopicName));
        services.AddHostedService<OutboxProcessor>();

        return services;
    }
}
