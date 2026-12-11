namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Contracts;

public sealed record InvoiceSummary(Guid InvoiceId, decimal Amount, string Currency);
