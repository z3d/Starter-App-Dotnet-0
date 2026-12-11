namespace StarterApp.Tests.SyntheticModules;

internal static class SyntheticModuleMap
{
    private const string Root = "StarterApp.Tests.SyntheticModules";

    public static readonly Conventions.ModuleMap Map = new(
        Root + ".Modules.",
        Root + ".Api.Modules.",
        [
            new(
                "Billing",
                Modules.Billing.Data.BillingDbContext.Schema,
                typeof(Modules.Billing.Data.BillingDbContext),
                () => new Modules.Billing.Data.BillingDbContext(
                    new DbContextOptionsBuilder<Modules.Billing.Data.BillingDbContext>()
                        .UseNpgsql("Host=convention-only;Database=convention-only;Username=x;Password=x")
                        .Options)),
            new(
                "Shipping",
                Modules.Shipping.Data.ShippingDbContext.Schema,
                typeof(Modules.Shipping.Data.ShippingDbContext),
                () => new Modules.Shipping.Data.ShippingDbContext(
                    new DbContextOptionsBuilder<Modules.Shipping.Data.ShippingDbContext>()
                        .UseNpgsql("Host=convention-only;Database=convention-only;Username=x;Password=x")
                        .Options)),
        ],
        new Dictionary<string, string>(StringComparer.Ordinal) { ["Assistant"] = "answers from a model and keeps nothing" });

    public static List<Type> Types() => typeof(SyntheticModuleMap).Assembly.GetTypes()
        .Where(t => t.Namespace?.StartsWith(Root + ".", StringComparison.Ordinal) == true)
        .ToList();
}
