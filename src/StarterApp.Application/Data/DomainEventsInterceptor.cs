using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using StarterApp.Application.Infrastructure.Outbox;

namespace StarterApp.Application.Data;

// A context without this interceptor writes no outbox rows and no audit stamps. EF Core calls it outside the retry strategy, so a retry cannot write the rows twice.
public sealed class DomainEventsInterceptor(TimeProvider timeProvider, ICurrentUser? currentUser = null) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        CaptureDomainEventsIntoOutbox(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        CaptureDomainEventsIntoOutbox(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void CaptureDomainEventsIntoOutbox(DbContext? context)
    {
        if (context is null)
            return;

        var now = timeProvider.GetUtcNow();
        MarkAggregatesWhoseChildRowsChange(context);
        StampAuditColumns(context, now, currentUser is { IsAuthenticated: true } ? currentUser.Subject : null);

        var newAggregates = context.ChangeTracker.Entries<AggregateRoot>()
            .Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity)
            .ToList();

        foreach (var aggregate in newAggregates)
            aggregate.RecordCreation();

        var aggregatesWithEvents = context.ChangeTracker.Entries<AggregateRoot>()
            .Where(entry => entry.Entity.DomainEvents.Count > 0)
            .Select(entry => entry.Entity)
            .ToList();

        if (aggregatesWithEvents.Count == 0)
            return;

        foreach (var aggregate in aggregatesWithEvents)
            aggregate.StampDomainEvents(now);

        var outboxMessages = aggregatesWithEvents
            .SelectMany(aggregate => aggregate.DomainEvents)
            .Select(OutboxMessage.Create)
            .ToList();

        if (outboxMessages.Count > 0)
            context.Set<OutboxMessage>().AddRange(outboxMessages);

        // Cleared before the save. Otherwise a retry from the handler would write the outbox rows twice.
        foreach (var aggregate in aggregatesWithEvents)
            aggregate.ClearDomainEvents();
    }

    // A change to a child row alone leaves the aggregate's own row, and so its xmin, as it was, and two such changes would both pass.
    // The same holds for a row that is no aggregate but has a concurrency token of its own and child rows.
    private static void MarkAggregatesWhoseChildRowsChange(DbContext context)
    {
        var tracked = context.ChangeTracker.Entries().ToList();
        var owners = new OwnerLookup(tracked);
        var changed = tracked
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .SelectMany(owners.WithOwners)
            .Where(entry => entry.Entity is not AggregateRoot)
            .ToHashSet();

        // The row above a changed one counts as changed for the row above it, written or not, so the pass runs again until nothing new is reached.
        var reached = new HashSet<EntityEntry>();
        while (changed.Count > 0)
        {
            var above = new HashSet<EntityEntry>();
            foreach (var parent in tracked.Where(entry => entry.State == EntityState.Unchanged && !reached.Contains(entry)))
            {
                var childRowChanges = parent.Collections
                    .Select(collection => collection.Metadata)
                    .OfType<INavigation>()
                    .Any(navigation => changed.Any(child => navigation.ForeignKey.DeclaringEntityType.IsAssignableFrom(child.Metadata) && PointsAt(child, navigation.ForeignKey, parent)));
                if (!childRowChanges)
                    continue;

                if ((parent.Entity is AggregateRoot || HasConcurrencyToken(parent)) && parent.Metadata.FindProperty("LastUpdated") is not null)
                    parent.Property("LastUpdated").IsModified = true;
                // An insert-only aggregate has neither, nothing to move, and its table may refuse any UPDATE.
                else if (HasConcurrencyToken(parent))
                    parent.State = EntityState.Modified;

                if (parent.Entity is not AggregateRoot)
                    above.Add(parent);
            }

            reached.UnionWith(above);
            changed = above;
        }
    }

    private static bool HasConcurrencyToken(EntityEntry entry) => entry.Metadata.GetProperties().Any(property => property.IsConcurrencyToken);

    // A row that left one parent for another points at the first by its original value and at the second by its current one.
    private static bool PointsAt(EntityEntry child, IForeignKey foreignKey, EntityEntry parent) =>
        (child.State != EntityState.Deleted && PointsAt(child, foreignKey, parent, original: false))
        || (child.State is EntityState.Deleted or EntityState.Modified && PointsAt(child, foreignKey, parent, original: true));

    private static bool PointsAt(EntityEntry child, IForeignKey foreignKey, EntityEntry parent, bool original) =>
        foreignKey.Properties.Zip(foreignKey.PrincipalKey.Properties).All(pair => Equals(
            original ? child.Property(pair.First.Name).OriginalValue : child.Property(pair.First.Name).CurrentValue,
            parent.Property(pair.Second.Name).CurrentValue));

    // A value object a child owns is an entry of its own: replacing it can leave the child's entry unchanged. Owners are found by key, since a save may track thousands of rows.
    private sealed class OwnerLookup(List<EntityEntry> tracked)
    {
        private readonly Dictionary<IKey, Dictionary<object, EntityEntry>> _byKey = [];

        public IEnumerable<EntityEntry> WithOwners(EntityEntry entry)
        {
            yield return entry;
            while (entry.Metadata.FindOwnership() is { } ownership && Owner(entry, ownership) is { } owner)
            {
                yield return owner;
                entry = owner;
            }
        }

        private EntityEntry? Owner(EntityEntry owned, IForeignKey ownership)
        {
            if (ownership.Properties.Count != 1)
                return tracked.FirstOrDefault(candidate => ownership.PrincipalEntityType.IsAssignableFrom(candidate.Metadata) && PointsAt(owned, ownership, candidate));

            var key = ownership.PrincipalKey;
            if (!_byKey.TryGetValue(key, out var entries))
            {
                entries = [];
                foreach (var candidate in tracked.Where(candidate => key.DeclaringEntityType.IsAssignableFrom(candidate.Metadata)))
                {
                    if (candidate.Property(key.Properties[0].Name).CurrentValue is { } value)
                        entries.TryAdd(value, candidate);
                }

                _byKey[key] = entries;
            }

            var points = owned.State == EntityState.Deleted ? owned.Property(ownership.Properties[0].Name).OriginalValue : owned.Property(ownership.Properties[0].Name).CurrentValue;
            return points is not null && entries.TryGetValue(points, out var owner) && ownership.PrincipalEntityType.IsAssignableFrom(owner.Metadata) ? owner : null;
        }
    }

    private static void StampAuditColumns(DbContext context, DateTimeOffset now, string? by)
    {
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
                continue;

            if (entry.State == EntityState.Added && entry.Metadata.FindProperty("DateCreated") is not null)
                entry.Property("DateCreated").CurrentValue = now;

            if (entry.Metadata.FindProperty("LastUpdated") is not null)
                entry.Property("LastUpdated").CurrentValue = now;

            // For a form that has to say who changed the record under it. Nobody, when the change is not a person's.
            if (entry.Metadata.FindProperty("LastUpdatedBy") is not null)
                entry.Property("LastUpdatedBy").CurrentValue = by;
        }
    }
}
