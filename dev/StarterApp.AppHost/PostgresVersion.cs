using Azure.Provisioning.PostgreSql;

namespace StarterApp.AppHost;

internal static class PostgresVersion
{
    public const string ImageTag = "16-alpine";
    public static PostgreSqlFlexibleServerVersion AzureServer => PostgreSqlFlexibleServerVersion.Sixteen;
}
