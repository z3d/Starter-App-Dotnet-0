namespace StarterApp.Tests.Domain;

// Holds the Order cases a mutation run found unguarded.
public class OrderGuardTests
{
    private const string Owner = "owner-7";
    private const string Tenant = "tenant-7";
    private static readonly Guid TestOrderId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Money TenDollars = Money.Create(10.00m, "USD");

    private static Order NewOrder() => new(1, Owner, Tenant, DateTimeOffset.UtcNow);

    private static Order OrderIn(OrderStatus status) =>
        Order.Reconstitute(TestOrderId, 1, TestOwnership.OwnerSubject, TestOwnership.TenantId, DateTimeOffset.UtcNow, status, DateTimeOffset.UtcNow, []);

    private static Order OrderOfThreeLines()
    {
        var order = NewOrder();
        order.AddItem(1, "Product 1", 2, TenDollars);
        order.AddItem(2, "Product 2", 1, Money.Create(20.00m, "USD"));
        order.AddItem(3, "Product 3", 3, Money.Create(5.00m, "USD"));
        return order;
    }

    private static string Refused(Action act) => Assert.Throws<DomainRuleException>(act).Message;

    [Fact]
    public void Constructor_WithEmptyId_IsRefused()
    {
        var exception = Assert.Throws<ArgumentException>(() => new Order(Guid.Empty, 1, Owner, Tenant, DateTimeOffset.UtcNow));

        Assert.StartsWith("Order id cannot be empty", exception.Message, StringComparison.Ordinal);
        Assert.Equal("id", exception.ParamName);
    }

    [Theory]
    [InlineData("", Tenant)]
    [InlineData(Owner, " ")]
    public void Constructor_WithBlankOwnerOrTenant_IsRefused(string ownerSubject, string tenantId)
    {
        Assert.ThrowsAny<ArgumentException>(() => new Order(1, ownerSubject, tenantId, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Constructor_KeepsTheOwnerAndTenantItWasGiven()
    {
        var order = NewOrder();

        Assert.Equal(Owner, order.OwnerSubject);
        Assert.Equal(Tenant, order.TenantId);
    }

    [Fact]
    public void AddItem_GivesTheItemTheTenantOfTheOrder()
    {
        var order = NewOrder();
        var item = new OrderItem(TestOrderId, 1, "Product 1", 1, TenDollars);

        order.AddItem(item);

        Assert.Equal(Tenant, item.TenantId);
    }

    [Fact]
    public void AddItem_ByProductDetails_GivesTheItemTheTenantOfTheOrder()
    {
        var order = NewOrder();

        var item = order.AddItem(1, "Product 1", 1, TenDollars);

        Assert.Equal(Tenant, item.TenantId);
        Assert.Same(item, Assert.Single(order.Items));
    }

    [Fact]
    public void AddItem_WhenTheItemTakesTheTotalPastTheMaximum_IsRefused()
    {
        var order = NewOrder();
        order.AddItem(new OrderItem(TestOrderId, 1, "Product 1", 1, Money.Create(Money.MaxAmount - 0.01m, "USD"), 0m));

        var message = Refused(() => order.AddItem(new OrderItem(TestOrderId, 2, "Product 2", 1, Money.Create(0.02m, "USD"), 0m)));

        Assert.Equal($"Adding product 2 would take the order total including GST past the maximum supported value of {Money.MaxAmount}", message);
        Assert.Single(order.Items);
    }

    [Fact]
    public void AddItem_WhenTheTotalIsExactlyTheMaximum_IsAccepted()
    {
        var order = NewOrder();
        order.AddItem(1, "Product 1", 1, Money.Create(Money.MaxAmount - 0.01m, "USD"), 0m);

        order.AddItem(2, "Product 2", 1, Money.Create(0.01m, "USD"), 0m);

        Assert.Equal(Money.MaxAmount, order.GetTotalIncludingGst().Amount);
    }

    [Fact]
    public void AddItem_ByProductDetails_WhenOrderIsNotPending_IsRefused()
    {
        var order = OrderIn(OrderStatus.Confirmed);

        var message = Refused(() => order.AddItem(1, "Product 1", 1, TenDollars));

        Assert.Equal("Cannot add items to a non-pending order", message);
        Assert.Empty(order.Items);
    }

    [Fact]
    public void AddItem_ByProductDetails_WithNoUnitPrice_IsRefused()
    {
        var order = NewOrder();

        Assert.Throws<ArgumentNullException>(() => order.AddItem(1, "Product 1", 1, null!));
    }

    [Fact]
    public void AddItem_ByProductDetails_InAnotherCurrency_IsRefused()
    {
        var order = NewOrder();
        order.AddItem(1, "Product 1", 1, TenDollars);

        var message = Refused(() => order.AddItem(2, "Product 2", 1, Money.Create(10.00m, "AUD")));

        Assert.Equal("All order items must use the same currency", message);
        Assert.Single(order.Items);
    }

    [Fact]
    public void AddItem_ByProductDetails_ForAProductAlreadyOnTheOrder_ReplacesOnlyThatLine()
    {
        var order = NewOrder();
        order.AddItem(1, "Product 1", 2, TenDollars);
        order.AddItem(2, "Product 2", 4, TenDollars);

        order.AddItem(1, "Product 1", 5, TenDollars);

        Assert.Equal(2, order.Items.Count);
        Assert.Equal(5, order.Items.Single(item => item.ProductId == 1).Quantity);
        Assert.Equal(4, order.Items.Single(item => item.ProductId == 2).Quantity);
    }

    [Fact]
    public void AddItem_ByProductDetails_StopsAtTheMaximumNumberOfItems()
    {
        var order = NewOrder();
        for (var productId = 1; productId <= Order.MaxItems; productId++)
            order.AddItem(productId, $"Product {productId}", 1, TenDollars);

        var message = Refused(() => order.AddItem(Order.MaxItems + 1, "One too many", 1, TenDollars));

        Assert.Equal($"An order cannot contain more than {Order.MaxItems} items", message);
        Assert.Equal(Order.MaxItems, order.Items.Count);
    }

    [Fact]
    public void AddItem_ByProductDetails_AtTheMaximumNumberOfItems_StillReplacesAnExistingLine()
    {
        var order = NewOrder();
        for (var productId = 1; productId <= Order.MaxItems; productId++)
            order.AddItem(productId, $"Product {productId}", 1, TenDollars);

        order.AddItem(1, "Product 1", 5, TenDollars);

        Assert.Equal(Order.MaxItems, order.Items.Count);
        Assert.Equal(5, order.Items.Single(item => item.ProductId == 1).Quantity);
    }

    [Fact]
    public void UpdateStatus_RaisesOneStatusChangedEvent()
    {
        var order = NewOrder();

        order.UpdateStatus(OrderStatus.Confirmed);

        var raised = Assert.IsType<OrderStatusChangedDomainEvent>(Assert.Single(order.DomainEvents));
        Assert.Equal("Pending", raised.PreviousStatus);
        Assert.Equal("Confirmed", raised.NewStatus);
    }

    [Fact]
    public void StartProcessing_MovesAConfirmedOrderToProcessing()
    {
        var order = OrderIn(OrderStatus.Confirmed);

        order.StartProcessing();

        Assert.Equal(OrderStatus.Processing, order.Status);
    }

    [Fact]
    public void Ship_MovesAProcessingOrderToShipped()
    {
        var order = OrderIn(OrderStatus.Processing);

        order.Ship();

        Assert.Equal(OrderStatus.Shipped, order.Status);
    }

    [Fact]
    public void Deliver_MovesAShippedOrderToDelivered()
    {
        var order = OrderIn(OrderStatus.Shipped);

        order.Deliver();

        Assert.Equal(OrderStatus.Delivered, order.Status);
    }

    [Fact]
    public void Totals_AddUpEveryLineOfTheOrder()
    {
        var order = OrderOfThreeLines();

        Assert.Equal(Money.Create(55.00m, "USD"), order.GetTotalExcludingGst());
        Assert.Equal(Money.Create(60.50m, "USD"), order.GetTotalIncludingGst());
        Assert.Equal(Money.Create(5.50m, "USD"), order.GetTotalGstAmount());
    }

    [Fact]
    public void Totals_OfAnOrderWithNoItems_SayWhyThereIsNoTotal()
    {
        const string expected = "An order with no items has no currency, so it has no total";
        var order = NewOrder();

        Assert.Equal(expected, Refused(() => order.GetTotalExcludingGst()));
        Assert.Equal(expected, Refused(() => order.GetTotalIncludingGst()));
        Assert.Equal(expected, Refused(() => order.GetTotalGstAmount()));
    }

    [Theory]
    [InlineData(OrderStatus.Pending, false)]
    [InlineData(OrderStatus.Confirmed, false)]
    [InlineData(OrderStatus.Processing, false)]
    [InlineData(OrderStatus.Shipped, false)]
    [InlineData(OrderStatus.Delivered, true)]
    [InlineData(OrderStatus.Cancelled, true)]
    public void IsFinal_IsTrueOnlyForDeliveredAndCancelled(OrderStatus status, bool expected)
    {
        Assert.Equal(expected, Order.IsFinal(status));
    }

    [Fact]
    public void CanTransition_FromAStatusThatDoesNotExist_IsFalse()
    {
        Assert.False(Order.CanTransition((OrderStatus)99, OrderStatus.Confirmed));
    }
}
