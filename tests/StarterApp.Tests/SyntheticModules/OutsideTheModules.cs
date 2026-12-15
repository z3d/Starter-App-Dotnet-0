namespace StarterApp.Tests.SyntheticModules.Api.Modules.Billing
{
    public static class InvoiceEndpoints
    {
        public static StarterApp.Tests.SyntheticModules.Modules.Billing.Application.IssueInvoiceCommand Bind(decimal amount, string currency) => new(amount, currency);
    }
}

namespace StarterApp.Tests.SyntheticModules.Host
{
    public static class Composition
    {
        public static IServiceCollection Compose(IServiceCollection services) =>
            StarterApp.Tests.SyntheticModules.Modules.Billing.BillingModule.AddBillingModule(services);
    }

    public sealed record FindInvoiceFromOutsideQuery(Guid InvoiceId) : IQuery<StarterApp.Tests.SyntheticModules.Modules.Billing.Contracts.InvoiceSummary?>;

    public static class ReachesIntoBillingFromOutside
    {
        public static Guid IdOf(StarterApp.Tests.SyntheticModules.Modules.Billing.Domain.Invoice invoice) => invoice.Id;
    }
}
