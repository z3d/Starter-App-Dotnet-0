namespace StarterApp.Tests.Conventions;

// Module-boundary rules from docs/ARCHITECTURE.md: modules communicate through Contracts namespaces and
// integration events only; each module's EF model maps exclusively to its own schema; hand-written SQL
// never crosses schemas; and tenant-owned entities carry the full tenancy machinery. ModuleRegistry is
// the single place a new module registers to inherit all of these rules.
public class ModuleConventionTests : ConventionTestBase
{
    // === Reference rule ===

    [DerivedProjectFact]
    public void TypesOutsideAModule_MustReferenceOnlyItsContractsAndRegistration()
    {
        var failures = new List<string>();

        foreach (var type in ApplicationTypes().Where(t => !IsCompilerGenerated(t)))
        {
            var owningModule = ModuleRegistry.GetOwningModule(type);

            foreach (var referenced in GetReferencedTypes(type))
            {
                var referencedModule = ModuleRegistry.GetOwningModule(referenced);
                if (referencedModule == null || referencedModule == owningModule)
                    continue;

                if (ModuleRegistry.IsContractsNamespace(referenced.Namespace, referencedModule) ||
                    ModuleRegistry.IsModuleRegistrationType(referenced, referencedModule))
                    continue;

                failures.Add($"{type.FullName} references {referenced.FullName} — only Modules/{referencedModule}/Contracts/* " +
                             $"and {referencedModule}Module (DI registration) are visible outside the module.");
            }
        }

        Assert.True(failures.Count == 0,
            "Module internals must not be referenced from outside the module:\n" + string.Join("\n", failures.Distinct()));
    }

    // === Schema rule ===

    [DerivedProjectFact]
    public void ModuleDbContexts_MustMapOnlyTheirOwnSchemaAndTheirOwnEntities()
    {
        var failures = new List<string>();

        foreach (var module in ModuleRegistry.Modules)
        {
            using var context = module.CreateModelContext();

            foreach (var entityType in context.Model.GetEntityTypes())
            {
                // The two shared platform tables a module maps: the outbox its events are captured into and the idempotency records of its keyed creates (docs/DECISIONS.md).
                if (entityType.ClrType is var platform && (platform == typeof(OutboxMessage) || platform == typeof(StarterApp.Application.Infrastructure.Idempotency.IdempotencyRecord)) && entityType.GetSchema() == "public")
                    continue;

                var schema = entityType.GetSchema() ?? context.Model.GetDefaultSchema();
                if (schema != module.Schema)
                    failures.Add($"{module.Name}: {entityType.ClrType.Name} maps to schema '{schema ?? "public"}' — the module owns '{module.Schema}' only.");

                var sharedKernelValueObject = entityType.IsOwned() && entityType.ClrType.Assembly == typeof(Money).Assembly;
                if (!sharedKernelValueObject && ModuleRegistry.GetOwningModule(entityType.ClrType) != module.Name)
                    failures.Add($"{module.Name}: {entityType.ClrType.FullName} is mapped by {module.DbContextType.Name} but lives outside the module.");
            }
        }

        Assert.True(failures.Count == 0,
            "Each module's EF model must map only its own schema and its own entities:\n" + string.Join("\n", failures));
    }

    [DerivedProjectFact]
    public void ApplicationDbContext_MustNotMapModuleEntities()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"module-isolation-{Guid.NewGuid()}")
            .Options;

        using var context = new ApplicationDbContext(options);

        var leaked = context.Model.GetEntityTypes()
            .Where(entityType => ModuleRegistry.GetOwningModule(entityType.ClrType) != null)
            .Select(entityType => entityType.ClrType.FullName)
            .ToList();

        Assert.True(leaked.Count == 0,
            "ApplicationDbContext (the platform outbox, public schema) must not map module entities — its configuration " +
            "sweep is namespace-filtered and must stay that way:\n" + string.Join("\n", leaked!));
    }

    // === Cross-schema SQL rule ===

    [DerivedProjectFact]
    public void SqlLiterals_MustNotReferenceAnotherModulesSchema()
    {
        var failures = new List<string>();

        foreach (var type in ApplicationTypes().Where(t => !IsCompilerGenerated(t)))
        {
            var owningModule = ModuleRegistry.GetOwningModule(type);

            var sqlLiterals = ExtractStringLiterals(type)
                .Where(literal => Regex.IsMatch(literal, @"\b(SELECT|INSERT|UPDATE|DELETE|FROM|JOIN)\b", RegexOptions.IgnoreCase));

            foreach (var literal in sqlLiterals)
            {
                foreach (var module in ModuleRegistry.Modules)
                {
                    if (module.Name == owningModule)
                        continue;

                    if (Regex.IsMatch(literal, $@"\b{Regex.Escape(module.Schema)}\.\w+", RegexOptions.IgnoreCase))
                        failures.Add($"{type.FullName} embeds SQL referencing '{module.Schema}.' — cross-module reads go " +
                                     $"through the {module.Name} Contracts interfaces, never its tables.");
                }
            }
        }

        Assert.True(failures.Count == 0,
            "Hand-written SQL must not reference another module's schema-qualified tables:\n" + string.Join("\n", failures.Distinct()));
    }

    // === Contracts shape rules ===

    [DerivedProjectFact]
    public void ContractTypes_MustBeImmutable()
    {
        var contractTypes = ApplicationTypes()
            .Where(t => !IsCompilerGenerated(t) &&
                   ModuleRegistry.GetOwningModule(t) is { } module &&
                   ModuleRegistry.IsContractsNamespace(t.Namespace, module))
            .ToList();

        Assert.NotEmpty(contractTypes);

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

        Assert.True(failures.Count == 0,
            "Module contract types must be immutable:\n" + string.Join("\n", failures));
    }

    [DerivedProjectFact]
    public void ModuleIntegrationEvents_MustLiveInContractsNamespaces()
    {
        // Module-raised domain events ARE the integration/wire contracts (recorded decision in
        // AGENTS.md), so they must be public module surface: Contracts namespace, immutable (covered
        // by ContractTypes_MustBeImmutable once they land there). Empty cohort today — the rule exists
        // so the first module event cannot land as a module internal.
        var offenders = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(StarterApp.SharedKernel.Abstractions.IDomainEvent).IsAssignableFrom(t))
            .Where(t => ModuleRegistry.GetOwningModule(t) is not { } module || !ModuleRegistry.IsContractsNamespace(t.Namespace, module))
            .Select(t => t.FullName)
            .ToList();

        Assert.True(offenders.Count == 0,
            "Module integration events must live in the module's Contracts namespace:\n" + string.Join("\n", offenders!));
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
