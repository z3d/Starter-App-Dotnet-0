using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace StarterApp.Application.Data;

// The version before is the one this request read, and the save is refused unless it still stood (xmin is the concurrency token). So "from" is what the record
// was the moment before this save, and nobody else's change lies between the two.
public sealed class RecordVersionsInterceptor(RecordVersions? versions) : SaveChangesInterceptor
{
    private readonly Dictionary<object, uint?> _before = new(ReferenceEqualityComparer.Instance);

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Before(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Before(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        After(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        After(eventData.Context);
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    private void Before(DbContext? context)
    {
        _before.Clear();
        if (versions is null || context is null)
            return;
        foreach (var entry in Versioned(context))
            _before[entry.Entity] = entry.State == EntityState.Added ? null : (uint)entry.Property("RowVersion").CurrentValue!;
    }

    private void After(DbContext? context)
    {
        if (versions is null || context is null)
            return;
        foreach (var entry in Versioned(context))
        {
            var now = (uint)entry.Property("RowVersion").CurrentValue!;
            if (_before.TryGetValue(entry.Entity, out var before) && before != now)
                versions.Moved(entry.Property("Id").CurrentValue!, before, now);
        }
    }

    private static IEnumerable<EntityEntry> Versioned(DbContext context) =>
        context.ChangeTracker.Entries().Where(entry => entry.Metadata.FindProperty("RowVersion")?.ClrType == typeof(uint) && entry.Metadata.FindProperty("Id") is not null).ToList();
}
