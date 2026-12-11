using StarterApp.Tests.Conventions;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Data;
using StarterApp.Tests.SyntheticModules.Modules.Shipping.Data;

namespace StarterApp.Tests.SyntheticModules;

internal static class SyntheticModuleMap
{
    private const string Root = "StarterApp.Tests.SyntheticModules";

    public static readonly ModuleMap Map = new(
        Root + ".Modules.",
        Root + ".Api.Modules.",
        [
            new(
                "Billing",
                BillingDbContext.Schema,
                typeof(BillingDbContext),
                () => new BillingDbContext(
                    new DbContextOptionsBuilder<BillingDbContext>()
                        .UseNpgsql("Host=convention-only;Database=convention-only;Username=x;Password=x")
                        .Options)),
            new(
                "Shipping",
                ShippingDbContext.Schema,
                typeof(ShippingDbContext),
                () => new ShippingDbContext(
                    new DbContextOptionsBuilder<ShippingDbContext>()
                        .UseNpgsql("Host=convention-only;Database=convention-only;Username=x;Password=x")
                        .Options)),
        ],
        new Dictionary<string, string>(StringComparer.Ordinal) { ["Assistant"] = "answers from a model and keeps nothing" });

    public static List<Type> Types() => typeof(SyntheticModuleMap).Assembly.GetTypes()
        .Where(t => t.Namespace?.StartsWith(Root + ".", StringComparison.Ordinal) == true)
        .ToList();
}
