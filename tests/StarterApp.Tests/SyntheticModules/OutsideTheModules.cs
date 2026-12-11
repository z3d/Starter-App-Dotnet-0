using StarterApp.Tests.SyntheticModules.Modules.Billing;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Application;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Domain;

namespace StarterApp.Tests.SyntheticModules.Api.Modules.Billing
{
    public static class InvoiceEndpoints
    {
        public static IssueInvoiceCommand Bind(decimal amount, string currency) => new(amount, currency);
    }
}

namespace StarterApp.Tests.SyntheticModules.Host
{
    public static class Composition
    {
        public static IServiceCollection Compose(IServiceCollection services) => services.AddBillingModule();
    }

    public static class ReachesIntoBillingFromOutside
    {
        public static Guid IdOf(Invoice invoice) => invoice.Id;
    }
}
