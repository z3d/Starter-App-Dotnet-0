using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using StarterApp.Application.Infrastructure.Outbox;

namespace StarterApp.Application.Data;

// A context without this interceptor writes no outbox rows and no audit stamps. EF Core calls it outside the retry strategy, so a retry cannot write the rows twice.
public sealed class DomainEventsInterceptor(TimeProvider timeProvider) : SaveChangesInterceptor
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
        StampAuditColumns(context, now);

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
    private static void MarkAggregatesWhoseChildRowsChange(DbContext context)
    {
        var tracked = context.ChangeTracker.Entries().ToList();
        var changed = tracked
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .SelectMany(entry => WithOwners(entry, tracked))
            .Where(entry => entry.Entity is not AggregateRoot)
            .Distinct()
            .ToList();
        if (changed.Count == 0)
            return;

        foreach (var aggregate in tracked.Where(entry => entry is { Entity: AggregateRoot, State: EntityState.Unchanged }))
        {
            var childRowChanges = aggregate.Collections
                .Select(collection => collection.Metadata)
                .OfType<INavigation>()
                .Any(navigation => changed.Any(child => navigation.ForeignKey.DeclaringEntityType.IsAssignableFrom(child.Metadata) && PointsAt(child, navigation.ForeignKey, aggregate)));
            if (!childRowChanges)
                continue;

            if (aggregate.Metadata.FindProperty("LastUpdated") is not null)
                aggregate.Property("LastUpdated").IsModified = true;
            // An insert-only aggregate has neither, nothing to move, and its table may refuse any UPDATE.
            else if (aggregate.Metadata.GetProperties().Any(property => property.IsConcurrencyToken))
                aggregate.State = EntityState.Modified;
        }
    }

    // A value object a child owns is an entry of its own: replacing it can leave the child's entry unchanged.
    private static IEnumerable<EntityEntry> WithOwners(EntityEntry entry, List<EntityEntry> tracked)
    {
        yield return entry;
        while (entry.Metadata.FindOwnership() is { } ownership
               && tracked.FirstOrDefault(candidate => ownership.PrincipalEntityType.IsAssignableFrom(candidate.Metadata) && PointsAt(entry, ownership, candidate)) is { } owner)
        {
            yield return owner;
            entry = owner;
        }
    }

    private static bool PointsAt(EntityEntry child, IForeignKey foreignKey, EntityEntry aggregate) =>
        foreignKey.Properties.Zip(foreignKey.PrincipalKey.Properties).All(pair => Equals(
            child.State == EntityState.Deleted ? child.Property(pair.First.Name).OriginalValue : child.Property(pair.First.Name).CurrentValue,
            aggregate.Property(pair.Second.Name).CurrentValue));

    private static void StampAuditColumns(DbContext context, DateTimeOffset now)
    {
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
                continue;

            if (entry.State == EntityState.Added && entry.Metadata.FindProperty("DateCreated") is not null)
                entry.Property("DateCreated").CurrentValue = now;

            if (entry.Metadata.FindProperty("LastUpdated") is not null)
                entry.Property("LastUpdated").CurrentValue = now;
        }
    }
}
