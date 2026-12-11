namespace StarterApp.Tests.Conventions;

internal sealed record ModuleRegistration(string Name, string Schema, Type DbContextType, Func<DbContext> CreateModelContext);

internal static class ModuleRegistry
{
    // One row per module under Application/Modules; SyntheticModuleMap shows the shape of a row.
    public static readonly ModuleRegistration[] Modules = [];

    // A module that owns no data (no schema, no DbContext), by name, with the reason; it takes no row in Modules.
    public static readonly Dictionary<string, string> ModulesWithNoData = new(StringComparer.Ordinal);

    public static readonly ModuleMap Map = new(
        typeof(StarterApp.Application.IApplicationMarker).Assembly.GetName().Name + ".Modules.",
        typeof(IApiMarker).Assembly.GetName().Name + ".Modules.",
        Modules,
        ModulesWithNoData);
}

internal sealed class ModuleMap(
    string modulesNamespaceRoot,
    string endpointModulesNamespaceRoot,
    IReadOnlyList<ModuleRegistration> modules,
    IReadOnlyDictionary<string, string>? modulesWithNoData = null)
{
    public string ModulesNamespaceRoot { get; } = modulesNamespaceRoot;

    public string EndpointModulesNamespaceRoot { get; } = endpointModulesNamespaceRoot;

    public IReadOnlyList<ModuleRegistration> Modules { get; } = modules;

    public IReadOnlyDictionary<string, string> ModulesWithNoData { get; } = modulesWithNoData ?? new Dictionary<string, string>();

    public bool IsModuleType(Type type) => GetOwningModule(type) != null;

    public string? GetOwningModule(Type type) => GetOwningModule(type.Namespace);

    public string? GetOwningModule(string? typeNamespace)
    {
        var root = new[] { ModulesNamespaceRoot, EndpointModulesNamespaceRoot }
            .FirstOrDefault(r => typeNamespace?.StartsWith(r, StringComparison.Ordinal) == true);
        if (root == null)
            return null;

        var rest = typeNamespace![root.Length..];
        var dot = rest.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? rest : rest[..dot];
    }

    public bool IsContractsNamespace(string? typeNamespace, string module)
    {
        var contractsRoot = $"{ModulesNamespaceRoot}{module}.Contracts";
        return typeNamespace == contractsRoot ||
               typeNamespace?.StartsWith(contractsRoot + ".", StringComparison.Ordinal) == true;
    }

    // The composition root calls Add<Module>Module(), so the registration class at the module root is visible beside Contracts.
    public bool IsModuleRegistrationType(Type type, string module)
    {
        return type.Name == module + "Module" && type.Namespace == ModulesNamespaceRoot + module;
    }
}
