namespace StarterApp.Tests.SyntheticModules.Modules.Ledger.Domain;

public sealed class Entry
{
    public Guid Id { get; } = Guid.CreateVersion7();
}
