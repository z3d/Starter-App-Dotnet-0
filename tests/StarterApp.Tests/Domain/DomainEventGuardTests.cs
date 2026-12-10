namespace StarterApp.Tests.Domain;

// Holds the cases a mutation run found unguarded in AggregateRoot and the two order events.
public class DomainEventGuardTests
{
    private const string Owner = "owner-7";
    private const string Tenant = "tenant-7";

    private static Order OrderOfThreeLines()
    {
        var order = new Order(42, Owner, Tenant, DateTimeOffset.UtcNow);
        order.AddItem(1, "Product 1", 2, Money.Create(10.00m, "USD"));
        order.AddItem(2, "Product 2", 1, Money.Create(20.00m, "USD"));
        order.AddItem(3, "Product 3", 3, Money.Create(5.00m, "USD"));
        return order;
    }

    private sealed class BareAggregate : AggregateRoot
    {
        public void Raise(IDomainEvent domainEvent) => RaiseDomainEvent(domainEvent);
    }

    [Fact]
    public void RaiseDomainEvent_WithNoEvent_IsRefused()
    {
        var aggregate = new BareAggregate();

        Assert.Throws<ArgumentNullException>(() => aggregate.Raise(null!));
        Assert.Empty(aggregate.DomainEvents);
    }

    [Fact]
    public void StampDomainEvents_GivesEveryRaisedEventTheSameInstant()
    {
        var instant = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var order = OrderOfThreeLines();
        order.RecordCreation();
        order.Confirm();

        order.StampDomainEvents(instant);

        Assert.Equal(2, order.DomainEvents.Count);
        Assert.All(order.DomainEvents, domainEvent => Assert.Equal(instant, domainEvent.OccurredOnUtc));
        Assert.Equal(instant, order.DomainEvents.OfType<OrderStatusChangedDomainEvent>().Single().LastUpdated);
    }

    [Fact]
    public void OrderCreatedDomainEvent_WithNoOrder_IsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => new OrderCreatedDomainEvent(null!));
    }

    [Fact]
    public void RecordCreation_RaisesAnEventDescribingTheWholeOrder()
    {
        var order = OrderOfThreeLines();

        order.RecordCreation();

        var raised = Assert.IsType<OrderCreatedDomainEvent>(Assert.Single(order.DomainEvents));
        Assert.Equal("order.created.v1", raised.EventType);
        Assert.Equal(order.Id, raised.OrderId);
        Assert.Equal(42, raised.CustomerId);
        Assert.Equal(Tenant, raised.TenantId);
        Assert.Equal(Owner, raised.OwnerSubject);
        Assert.Equal("Pending", raised.Status);
        Assert.Equal(3, raised.LineItemCount);
        Assert.Equal(6, raised.TotalQuantity);
        Assert.Equal(55.00m, raised.TotalExcludingGst);
        Assert.Equal(60.50m, raised.TotalIncludingGst);
        Assert.Equal(5.50m, raised.TotalGstAmount);
        Assert.Equal("USD", raised.Currency);
    }

    [Fact]
    public void OrderStatusChangedDomainEvent_WithNoOrder_IsRefused()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new OrderStatusChangedDomainEvent(null!, OrderStatus.Pending, OrderStatus.Confirmed));
    }

    [Fact]
    public void Confirm_RaisesAnEventDescribingTheChange()
    {
        var order = OrderOfThreeLines();

        order.Confirm();

        var raised = Assert.IsType<OrderStatusChangedDomainEvent>(Assert.Single(order.DomainEvents));
        Assert.Equal("order.status-changed.v1", raised.EventType);
        Assert.Equal(order.Id, raised.OrderId);
        Assert.Equal(42, raised.CustomerId);
        Assert.Equal(Tenant, raised.TenantId);
        Assert.Equal(Owner, raised.OwnerSubject);
        Assert.Equal("Pending", raised.PreviousStatus);
        Assert.Equal("Confirmed", raised.NewStatus);
    }
}
