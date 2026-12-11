using Aspire.Hosting.Azure;
using Azure.Provisioning;
using Azure.Provisioning.Authorization;
using Azure.Provisioning.Expressions;
using Azure.Provisioning.KeyVault;
using Azure.Provisioning.Primitives;
using Azure.Provisioning.Storage;

namespace StarterApp.AppHost;

public static class SessionKeyRing
{
    public const string ContainerName = "session-key-ring";
    public const string BlobName = "keys.xml";
    public const string KeyName = "session-key-ring";
    public const string KeyUriOutput = "sessionKeyRingKeyUri";

    public const string KeyVaultCryptoServiceEncryptionUserRoleId = "e147488a-f6f5-4113-8e2d-b22465e65bf6";

    public const string StorageBlobDataContributorRoleId = "ba92f5b4-2d11-453d-a403-e96b0029c9fe";

    public static void AddKey(AzureResourceInfrastructure infrastructure, BicepOutputReference principalId)
    {
        var vault = infrastructure.GetProvisionableResources().OfType<KeyVaultService>().Single();
        var key = new KeyVaultKey("session_key_ring_key")
        {
            Parent = vault,
            Name = KeyName,
            KeyType = "RSA",
            KeySize = 3072,
            KeyOperations = ["wrapKey", "unwrapKey"],
        };
        infrastructure.Add(key);
        infrastructure.Add(GrantOn(key, KeyVaultCryptoServiceEncryptionUserRoleId, principalId.AsProvisioningParameter(infrastructure, "api_principal_id"), "session_key_ring_key_role"));
        infrastructure.Add(new ProvisioningOutput(KeyUriOutput, typeof(string)) { Value = key.KeyUri });
    }

    public static void GrantContainer(AzureResourceInfrastructure infrastructure, BicepOutputReference principalId)
    {
        var container = infrastructure.GetProvisionableResources().OfType<BlobContainer>()
            .Single(candidate => candidate.Name.Compile().ToString() == $"'{ContainerName}'");
        infrastructure.Add(GrantOn(container, StorageBlobDataContributorRoleId, principalId.AsProvisioningParameter(infrastructure, "api_principal_id"), "session_key_ring_container_role"));
    }

    private static RoleAssignment GrantOn(ProvisionableResource scope, string roleId, ProvisioningParameter principalId, string identifier)
    {
        var role = BicepFunction.GetSubscriptionResourceId("Microsoft.Authorization/roleDefinitions", roleId);
        var scopeId = new MemberExpression(new IdentifierExpression(scope.BicepIdentifier), "id");
        return new RoleAssignment(identifier)
        {
            Name = BicepFunction.CreateGuid(scopeId, principalId, role),
            Scope = new IdentifierExpression(scope.BicepIdentifier),
            PrincipalId = principalId,
            PrincipalType = RoleManagementPrincipalType.ServicePrincipal,
            RoleDefinitionId = role,
        };
    }
}
