using Azure.Provisioning;
using Azure.Provisioning.KeyVault;
using Azure.Provisioning.Primitives;

namespace StarterApp.AppHost;

// Azure.Provisioning.KeyVault 1.1.0 has secrets but no keys; this is Microsoft.KeyVault/vaults/keys with the properties the session key ring needs.
public sealed class KeyVaultKey : ProvisionableResource
{
    private BicepValue<string>? _name;
    private BicepValue<string>? _keyType;
    private BicepValue<int>? _keySize;
    private BicepList<string>? _keyOperations;
    private BicepValue<string>? _keyUri;
    private ResourceReference<KeyVaultService>? _parent;

    public KeyVaultKey(string bicepIdentifier)
        : base(bicepIdentifier, "Microsoft.KeyVault/vaults/keys", "2023-07-01")
    {
    }

    public BicepValue<string> Name
    {
        get { Initialize(); return _name!; }
        set { Initialize(); _name!.Assign(value); }
    }

    public BicepValue<string> KeyType
    {
        get { Initialize(); return _keyType!; }
        set { Initialize(); _keyType!.Assign(value); }
    }

    public BicepValue<int> KeySize
    {
        get { Initialize(); return _keySize!; }
        set { Initialize(); _keySize!.Assign(value); }
    }

    public BicepList<string> KeyOperations
    {
        get { Initialize(); return _keyOperations!; }
        set { Initialize(); _keyOperations!.Assign(value); }
    }

    public BicepValue<string> KeyUri
    {
        get { Initialize(); return _keyUri!; }
    }

    public KeyVaultService? Parent
    {
        get { Initialize(); return _parent!.Value; }
        set { Initialize(); _parent!.Value = value; }
    }

    protected override void DefineProvisionableProperties()
    {
        base.DefineProvisionableProperties();
        _name = DefineProperty<string>(nameof(Name), ["name"], isRequired: true);
        _keyType = DefineProperty<string>(nameof(KeyType), ["properties", "kty"]);
        _keySize = DefineProperty<int>(nameof(KeySize), ["properties", "keySize"]);
        _keyOperations = DefineListProperty<string>(nameof(KeyOperations), ["properties", "keyOps"]);
        _keyUri = DefineProperty<string>(nameof(KeyUri), ["properties", "keyUri"], isOutput: true);
        _parent = DefineResource<KeyVaultService>(nameof(Parent), ["parent"], isRequired: true);
    }
}
