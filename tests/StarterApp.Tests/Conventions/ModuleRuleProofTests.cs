namespace StarterApp.Tests.Conventions;

// Billing keeps every module rule; Shipping, Ledger and the Host types break each one once.
public class ModuleRuleProofTests
{
    private static readonly List<Type> Synthetic = SyntheticModules.SyntheticModuleMap.Types();
    private static readonly ModuleMap Map = SyntheticModules.SyntheticModuleMap.Map;

    [Fact]
    public void TheRegistryRule_FailsAModuleWithNoRow()
    {
        Assert.Equal(["Ledger"], ModuleConventionTests.UnregisteredModules(Synthetic, Map));
    }

    [Fact]
    public void TheRegistryRule_AcceptsAModuleListedAsOwningNoData()
    {
        Assert.Contains(Synthetic, t => t == typeof(SyntheticModules.Modules.Assistant.AssistantModule));
        var unlisted = new ModuleMap(Map.ModulesNamespaceRoot, Map.EndpointModulesNamespaceRoot, Map.Modules);

        Assert.Equal(["Assistant", "Ledger"], ModuleConventionTests.UnregisteredModules(Synthetic, unlisted));
        Assert.Empty(ModuleConventionTests.NoDataFailures(Synthetic, Map));
    }

    [Fact]
    public void TheNoDataRule_FailsAListedModuleWithADbContextAndAListedNameWithNoModule()
    {
        var listed = new ModuleMap(Map.ModulesNamespaceRoot, Map.EndpointModulesNamespaceRoot, Map.Modules,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["Assistant"] = "keeps nothing", ["Shipping"] = "claimed", ["Archive"] = "gone" });

        Assert.Equal(
            [
                "Archive is listed in ModulesWithNoData, but there is no module of that name: take it off the list.",
                $"Shipping is listed in ModulesWithNoData, but it has a DbContext ({typeof(SyntheticModules.Modules.Shipping.Data.ShippingDbContext).FullName}): give it a row in ModuleRegistry.Modules with its schema and take it off the list.",
            ],
            ModuleConventionTests.NoDataFailures(Synthetic, listed));
    }

    [Fact]
    public void TheReferenceRule_FailsOnlyTheTypesThatReachIntoAnotherModule()
    {
        Assert.Contains(Synthetic, t => t == typeof(SyntheticModules.Modules.Shipping.Application.UsesBillingContracts));

        var failing = ModuleConventionTests.ReferenceFailures(Synthetic, Map)
            .Select(failure => failure[..failure.IndexOf(" references ", StringComparison.Ordinal)])
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            new[]
            {
                typeof(SyntheticModules.Host.ReachesIntoBillingFromOutside).FullName!,
                typeof(SyntheticModules.Modules.Shipping.Application.ReachesIntoBilling).FullName!,
                typeof(SyntheticModules.Modules.Shipping.Data.ShippingDbContext).FullName!,
            }.Order(StringComparer.Ordinal),
            failing);
    }

    [Fact]
    public void TheResultTypeRule_AdmitsAModulesOwnContract_AndFailsAnotherModulesAndOneReturnedFromOutside()
    {
        var failing = CqrsConventionTests.ResultTypeFailures(Synthetic, Map, out var queries, out var commands)
            .Select(failure => failure[..failure.IndexOf(" returns ", StringComparison.Ordinal)])
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Contains(typeof(SyntheticModules.Modules.Shipping.Application.TrackParcelQuery), queries);
        Assert.Contains(typeof(SyntheticModules.Modules.Billing.Application.IssueInvoiceCommand), commands);
        Assert.Equal(["FindInvoiceForParcelQuery", "FindInvoiceFromOutsideQuery", "InvoiceParcelCommand"], failing);
    }

    [Fact]
    public void TheSchemaRule_FailsAForeignSchemaAndAnotherModulesEntity()
    {
        var failures = ModuleConventionTests.SchemaFailures(Map);

        Assert.Equal(
            [
                "Shipping: Parcel maps to schema 'billing' — the module owns 'shipping' only.",
                $"Shipping: {typeof(SyntheticModules.Modules.Billing.Domain.Invoice).FullName} is mapped by ShippingDbContext but lives outside the module.",
            ],
            failures.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheApplicationDbContextRule_FailsAPlatformSweepThatPicksUpAModule()
    {
        using var unfiltered = new SweepingPlatformDbContext();
        using var filtered = new FilteredPlatformDbContext();

        Assert.Equal([typeof(SyntheticModules.Modules.Billing.Domain.Invoice).FullName!], ModuleConventionTests.ModuleEntitiesMappedBy(unfiltered, Map));
        Assert.Empty(ModuleConventionTests.ModuleEntitiesMappedBy(filtered, Map));
    }

    [Fact]
    public void TheCrossSchemaSqlRule_FailsSqlOverAnotherModulesTables()
    {
        Assert.Equal(
            [$"{typeof(SyntheticModules.Modules.Shipping.Application.ReadsBillingTables).FullName} embeds SQL referencing 'billing.' — cross-module reads go through the Billing Contracts interfaces, never its tables."],
            ModuleConventionTests.CrossSchemaSqlFailures(Synthetic, Map));
    }

    [Fact]
    public void TheContractRule_FailsAMutablePropertyAndAMutableField()
    {
        var contracts = ModuleConventionTests.ContractTypes(Synthetic, Map);

        Assert.Contains(typeof(SyntheticModules.Modules.Billing.Contracts.InvoiceSummary), contracts);
        Assert.Equal(
            [
                $"{typeof(SyntheticModules.Modules.Shipping.Contracts.ParcelSummary).FullName}.Reference has a public mutable setter — contract types cross module boundaries and must be immutable records (get/init only).",
                $"{typeof(SyntheticModules.Modules.Shipping.Contracts.ParcelSummary).FullName}.Weight is a public mutable field — contract types must be immutable.",
            ],
            ModuleConventionTests.MutableContractFailures(contracts));
    }

    [Fact]
    public void TheEventRule_FailsAnEventOutsideContracts()
    {
        Assert.Contains(typeof(SyntheticModules.Modules.Billing.Contracts.InvoiceIssuedDomainEvent), Synthetic);
        Assert.Equal(
            [typeof(SyntheticModules.Modules.Shipping.Domain.ParcelLostDomainEvent).FullName!],
            ModuleConventionTests.EventsOutsideContracts(Synthetic, Map));
    }

    private sealed class SweepingPlatformDbContext() : DbContext(
        new DbContextOptionsBuilder<SweepingPlatformDbContext>().UseInMemoryDatabase($"module-sweep-{Guid.NewGuid()}").Options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.ApplyConfigurationsFromAssembly(typeof(SweepingPlatformDbContext).Assembly);
    }

    private sealed class FilteredPlatformDbContext() : DbContext(
        new DbContextOptionsBuilder<FilteredPlatformDbContext>().UseInMemoryDatabase($"module-sweep-{Guid.NewGuid()}").Options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.ApplyConfigurationsFromAssembly(typeof(FilteredPlatformDbContext).Assembly, type => !Map.IsModuleType(type));
    }
}
