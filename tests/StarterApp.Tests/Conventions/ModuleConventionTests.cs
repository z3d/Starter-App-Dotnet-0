namespace StarterApp.Tests.Conventions;

// Each rule is a function over a set of types and a ModuleMap: the facts run it over the production code and ModuleRegistry, ModuleRuleProofTests over the synthetic modules.
public class ModuleConventionTests : ConventionTestBase
{
    private static List<Type> Production() => ApplicationTypes().ToList();

    // === Registry rule ===

    internal static List<string> UnregisteredModules(IEnumerable<Type> types, ModuleMap map) => types
        .Where(t => t.Namespace?.StartsWith(map.ModulesNamespaceRoot, StringComparison.Ordinal) == true)
        .Select(map.GetOwningModule)
        .OfType<string>()
        .Distinct()
        .Where(name => map.Modules.All(module => module.Name != name) && !map.ModulesWithNoData.ContainsKey(name))
        .Order(StringComparer.Ordinal)
        .ToList();

    internal static List<string> NoDataFailures(IReadOnlyCollection<Type> types, ModuleMap map)
    {
        var failures = new List<string>();
        foreach (var name in map.ModulesWithNoData.Keys.Order(StringComparer.Ordinal))
        {
            var moduleTypes = types.Where(t => map.GetOwningModule(t) == name).ToList();
            if (moduleTypes.Count == 0)
                failures.Add($"{name} is listed in ModulesWithNoData, but there is no module of that name: take it off the list.");
            foreach (var context in moduleTypes.Where(t => typeof(DbContext).IsAssignableFrom(t)).Order(Comparer<Type>.Create((a, b) => string.CompareOrdinal(a.FullName, b.FullName))))
                failures.Add($"{name} is listed in ModulesWithNoData, but it has a DbContext ({context.FullName}): give it a row in ModuleRegistry.Modules with its schema and take it off the list.");
        }

        return failures;
    }

    [DerivedProjectFact]
    public void ModulesWithNoData_HaveNoDbContext()
    {
        var failures = NoDataFailures(Production(), ModuleRegistry.Map);

        Assert.True(failures.Count == 0,
            "A module listed in ModuleRegistry.ModulesWithNoData must exist and own no data (.claude/skills/module-authoring/SKILL.md):\n" +
            string.Join("\n", failures));
    }

    [DerivedProjectFact]
    public void EveryModule_HasARowInTheRegistry()
    {
        var missing = UnregisteredModules(Production(), ModuleRegistry.Map);

        Assert.True(missing.Count == 0,
            "These modules have no row in ModuleRegistry.Modules, so the schema and SQL rules do not check them. Add one row " +
            "each, with the module's schema and an offline DbContext, or, for a module that owns no data, list it in " +
            "ModuleRegistry.ModulesWithNoData with the reason (.claude/skills/module-authoring/SKILL.md):\n" + string.Join("\n", missing));
    }

    // === Reference rule ===

    internal static List<string> ReferenceFailures(IEnumerable<Type> types, ModuleMap map)
    {
        var failures = new List<string>();

        foreach (var type in types.Where(t => !IsCompilerGenerated(t)))
        {
            var owningModule = map.GetOwningModule(type);

            foreach (var referenced in GetReferencedTypes(type))
            {
                var referencedModule = map.GetOwningModule(referenced);
                if (referencedModule == null || referencedModule == owningModule)
                    continue;

                if (map.IsContractsNamespace(referenced.Namespace, referencedModule) ||
                    map.IsModuleRegistrationType(referenced, referencedModule))
                    continue;

                failures.Add($"{type.FullName} references {referenced.FullName} — only Modules/{referencedModule}/Contracts/* " +
                             $"and {referencedModule}Module (DI registration) are visible outside the module.");
            }
        }

        return failures.Distinct().ToList();
    }

    [DerivedProjectFact]
    public void TypesOutsideAModule_MustReferenceOnlyItsContractsAndRegistration()
    {
        var failures = ReferenceFailures(Production(), ModuleRegistry.Map);

        Assert.True(failures.Count == 0,
            "Module internals must not be referenced from outside the module:\n" + string.Join("\n", failures));
    }

    // === Schema rule ===

    internal static List<string> SchemaFailures(ModuleMap map)
    {
        var failures = new List<string>();

        foreach (var module in map.Modules)
        {
            using var context = module.CreateModelContext();

            foreach (var entityType in context.Model.GetEntityTypes())
            {
                // The two shared platform tables a module maps: the outbox its events are captured into and the idempotency records of its keyed creates.
                if (entityType.ClrType is var platform && (platform == typeof(OutboxMessage) || platform == typeof(StarterApp.Application.Infrastructure.Idempotency.IdempotencyRecord)) && entityType.GetSchema() == "public")
                    continue;

                var schema = entityType.GetSchema() ?? context.Model.GetDefaultSchema();
                if (schema != module.Schema)
                    failures.Add($"{module.Name}: {entityType.ClrType.Name} maps to schema '{schema ?? "public"}' — the module owns '{module.Schema}' only.");

                var sharedKernelValueObject = entityType.IsOwned() && entityType.ClrType.Assembly == typeof(Money).Assembly;
                if (!sharedKernelValueObject && map.GetOwningModule(entityType.ClrType) != module.Name)
                    failures.Add($"{module.Name}: {entityType.ClrType.FullName} is mapped by {module.DbContextType.Name} but lives outside the module.");
            }
        }

        return failures;
    }

    [DerivedProjectFact]
    public void ModuleDbContexts_MustMapOnlyTheirOwnSchemaAndTheirOwnEntities()
    {
        var failures = SchemaFailures(ModuleRegistry.Map);

        Assert.True(failures.Count == 0,
            "Each module's EF model must map only its own schema and its own entities:\n" + string.Join("\n", failures));
    }

    internal static List<string> ModuleEntitiesMappedBy(DbContext context, ModuleMap map) => context.Model.GetEntityTypes()
        .Where(entityType => map.GetOwningModule(entityType.ClrType) != null)
        .Select(entityType => entityType.ClrType.FullName!)
        .ToList();

    [DerivedProjectFact]
    public void ApplicationDbContext_MustNotMapModuleEntities()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"module-isolation-{Guid.NewGuid()}")
            .Options;

        using var context = new ApplicationDbContext(options);

        var leaked = ModuleEntitiesMappedBy(context, ModuleRegistry.Map);

        Assert.True(leaked.Count == 0,
            "ApplicationDbContext (the platform outbox, public schema) must not map module entities — its configuration " +
            "sweep is namespace-filtered and must stay that way:\n" + string.Join("\n", leaked));
    }

    // === Cross-schema SQL rule ===

    internal static List<string> CrossSchemaSqlFailures(IEnumerable<Type> types, ModuleMap map)
    {
        var failures = new List<string>();

        foreach (var type in types.Where(t => !IsCompilerGenerated(t)))
        {
            var owningModule = map.GetOwningModule(type);

            var sqlLiterals = ExtractStringLiterals(type)
                .Where(literal => Regex.IsMatch(literal, @"\b(SELECT|INSERT|UPDATE|DELETE|FROM|JOIN)\b", RegexOptions.IgnoreCase));

            foreach (var literal in sqlLiterals)
            {
                foreach (var module in map.Modules)
                {
                    if (module.Name == owningModule)
                        continue;

                    if (Regex.IsMatch(literal, $@"\b{Regex.Escape(module.Schema)}\.\w+", RegexOptions.IgnoreCase))
                        failures.Add($"{type.FullName} embeds SQL referencing '{module.Schema}.' — cross-module reads go " +
                                     $"through the {module.Name} Contracts interfaces, never its tables.");
                }
            }
        }

        return failures.Distinct().ToList();
    }

    [DerivedProjectFact]
    public void SqlLiterals_MustNotReferenceAnotherModulesSchema()
    {
        var failures = CrossSchemaSqlFailures(Production(), ModuleRegistry.Map);

        Assert.True(failures.Count == 0,
            "Hand-written SQL must not reference another module's schema-qualified tables:\n" + string.Join("\n", failures));
    }

    // === Contracts shape rules ===

    internal static List<Type> ContractTypes(IEnumerable<Type> types, ModuleMap map) => types
        .Where(t => !IsCompilerGenerated(t) &&
               map.GetOwningModule(t) is { } module &&
               map.IsContractsNamespace(t.Namespace, module))
        .ToList();

    internal static List<string> MutableContractFailures(IEnumerable<Type> contractTypes)
    {
        var failures = new List<string>();

        foreach (var type in contractTypes)
        {
            if (type.IsInterface || type.IsEnum || (type.IsAbstract && type.IsSealed))
                continue;

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var setter = property.GetSetMethod(false);
                if (setter != null && !IsInitOnly(setter))
                    failures.Add($"{type.FullName}.{property.Name} has a public mutable setter — contract types cross module " +
                                 "boundaries and must be immutable records (get/init only).");
            }

            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!field.IsInitOnly && !field.IsLiteral)
                    failures.Add($"{type.FullName}.{field.Name} is a public mutable field — contract types must be immutable.");
            }
        }

        return failures;
    }

    [DerivedProjectFact]
    public void ContractTypes_MustBeImmutable()
    {
        var contractTypes = ContractTypes(Production(), ModuleRegistry.Map);

        Assert.NotEmpty(contractTypes);

        var failures = MutableContractFailures(contractTypes);

        Assert.True(failures.Count == 0,
            "Module contract types must be immutable:\n" + string.Join("\n", failures));
    }

    // A domain event is the wire contract, so a module's event is public module surface.
    internal static List<string> EventsOutsideContracts(IEnumerable<Type> types, ModuleMap map) => types
        .Where(t => t.IsClass && !t.IsAbstract && typeof(IDomainEvent).IsAssignableFrom(t))
        .Where(t => map.GetOwningModule(t) is not { } module || !map.IsContractsNamespace(t.Namespace, module))
        .Select(t => t.FullName!)
        .ToList();

    [DerivedProjectFact]
    public void ModuleIntegrationEvents_MustLiveInContractsNamespaces()
    {
        var offenders = EventsOutsideContracts(Production(), ModuleRegistry.Map);

        Assert.True(offenders.Count == 0,
            "Module integration events must live in the module's Contracts namespace:\n" + string.Join("\n", offenders));
    }

    // === Helpers ===

    private static bool IsInitOnly(MethodInfo setter)
    {
        return setter.ReturnParameter.GetRequiredCustomModifiers()
            .Any(modifier => modifier.Name == "IsExternalInit");
    }

    private static IEnumerable<Type> GetReferencedTypes(Type type)
    {
        var results = new HashSet<Type>();

        void Add(Type? candidate)
        {
            if (candidate == null)
                return;

            if (candidate.IsByRef || candidate.IsArray || candidate.IsPointer)
            {
                Add(candidate.GetElementType());
                return;
            }

            if (candidate.IsGenericType && !candidate.IsGenericTypeDefinition)
            {
                foreach (var argument in candidate.GetGenericArguments())
                    Add(argument);
                Add(candidate.GetGenericTypeDefinition());
                return;
            }

            results.Add(candidate);
        }

        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        Add(type.BaseType);
        foreach (var implemented in type.GetInterfaces())
            Add(implemented);
        foreach (var field in type.GetFields(flags))
            Add(field.FieldType);
        foreach (var property in type.GetProperties(flags))
            Add(property.PropertyType);
        foreach (var constructor in type.GetConstructors(flags))
            foreach (var parameter in constructor.GetParameters())
                Add(parameter.ParameterType);
        foreach (var method in type.GetMethods(flags))
        {
            Add(method.ReturnType);
            foreach (var parameter in method.GetParameters())
                Add(parameter.ParameterType);
        }

        // IL-level references (call/callvirt/newobj, field access, type tokens) — catches usages that
        // never surface in a signature, including inside async state machines and lambdas.
        foreach (var method in GetAllMethodsIncludingStateMachines(type))
        {
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null)
                continue;

            var module = method.Module;

            IlInstructionWalker.Walk(il, (opcode, _, operandStart, operandSize) =>
            {
                if (operandSize < 4 || operandStart + 3 >= il.Length)
                    return;

                if (opcode is not (0x28 or 0x6F or 0x73 or 0x74 or 0x75 or 0x7B or 0x7C or 0x7D or 0x7E or 0x7F or 0x80 or 0x8C or 0xA5 or 0xD0))
                    return;

                var token = BitConverter.ToInt32(il, operandStart);
                try
                {
                    var member = module.ResolveMember(token);
                    if (member is Type resolvedType)
                    {
                        Add(resolvedType);
                    }
                    else
                    {
                        Add(member?.DeclaringType);
                        if (member is MethodBase { IsGenericMethod: true } methodBase)
                            foreach (var argument in methodBase.GetGenericArguments())
                                Add(argument);
                    }
                }
                catch
                {
                    // Unresolvable token (open generic instantiation) — skip.
                }
            });
        }

        return results;
    }
}
