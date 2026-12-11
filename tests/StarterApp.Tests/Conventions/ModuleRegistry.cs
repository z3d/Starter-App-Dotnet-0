namespace StarterApp.Tests.Conventions;

// The convention-test view of the module map (docs/ARCHITECTURE.md). Adding a module = adding one row
// here; every module-boundary rule (reference rule, schema rule, tenant rules, retention rule,
// cross-schema SQL rule) then covers it mechanically. CreateModelContext builds the module's EF model
// offline (no database) so model-shape rules run as plain unit tests.
internal sealed record ModuleRegistration(string Name, string Schema, Type DbContextType, Func<DbContext> CreateModelContext);

internal static class ModuleRegistry
{
    public const string ModulesNamespaceRoot = "StarterApp.Application.Modules.";
    public const string EndpointModulesNamespaceRoot = "StarterApp.Api.Modules.";

    public static readonly ModuleRegistration[] Modules = [];

    public static bool IsModuleType(Type type) => GetOwningModule(type) != null;

    public static string? GetOwningModule(Type type) => GetOwningModule(type.Namespace);

    public static string? GetOwningModule(string? typeNamespace)
    {
        var root = new[] { ModulesNamespaceRoot, EndpointModulesNamespaceRoot }
            .FirstOrDefault(r => typeNamespace?.StartsWith(r, StringComparison.Ordinal) == true);
        if (root == null)
            return null;

        var rest = typeNamespace![root.Length..];
        var dot = rest.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? rest : rest[..dot];
    }

    public static bool IsContractsNamespace(string? typeNamespace, string module)
    {
        var contractsRoot = $"{ModulesNamespaceRoot}{module}.Contracts";
        return typeNamespace == contractsRoot ||
               typeNamespace?.StartsWith(contractsRoot + ".", StringComparison.Ordinal) == true;
    }

    // The composition root must be able to call Add<Module>Module(); the static registration class at
    // the module's root namespace is therefore reachable from outside alongside Contracts.
    public static bool IsModuleRegistrationType(Type type, string module)
    {
        return type.Name == module + "Module" && type.Namespace == ModulesNamespaceRoot + module;
    }
}
