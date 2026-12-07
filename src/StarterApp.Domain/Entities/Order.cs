using StarterApp.Domain.Events;

namespace StarterApp.Domain.Entities;

public class Order : AggregateRoot, IStatusTransitions<OrderStatus>
{
    // CreateOrderCommandValidator reads this constant too, so the two limits cannot drift apart.
    public const int MaxItems = 50;

    private readonly List<OrderItem> _items = [];

    public Guid Id { get; private set; }
    public int CustomerId { get; private set; }
    public string OwnerSubject { get; private set; } = string.Empty;
    public string TenantId { get; private set; } = string.Empty;
    public DateTimeOffset OrderDate { get; private set; }
    public OrderStatus Status { get; private set; }
    public IReadOnlyList<OrderItem> Items
    {
        get => _items.AsReadOnly();
        private set { } // Required by EF Core property detection; data loaded via _items backing field (see ApplicationDbContext HasMany config with PropertyAccessMode.Field)
    }
    public DateTimeOffset DateCreated { get; private set; }
    public DateTimeOffset LastUpdated { get; private set; }
    public uint RowVersion { get; private set; }

    protected Order()
    {
        Status = OrderStatus.Pending;
    }

    public Order(int customerId, string ownerSubject, string tenantId, DateTimeOffset orderDate)
        : this(Guid.CreateVersion7(), customerId, ownerSubject, tenantId, orderDate)
    {
    }

    internal Order(Guid id, int customerId, string ownerSubject, string tenantId, DateTimeOffset orderDate)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Order id cannot be empty", nameof(id));

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customerId);
        OwnershipDefaults.Validate(ownerSubject, tenantId);

        // The Id is set here because the creation event is built before SaveChanges. Version 7 keeps inserts in order.
        Id = id;
        CustomerId = customerId;
        OwnerSubject = ownerSubject;
        TenantId = tenantId;
        OrderDate = orderDate;
        Status = OrderStatus.Pending;
    }

    public void AddItem(OrderItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (Status != OrderStatus.Pending)
            throw new DomainRuleException("Cannot add items to a non-pending order");

        EnsureCurrencyMatchesExistingItems(item.UnitPriceExcludingGst.Currency);
        EnsureOrderTotalWithinMaxAmount(item);

        var existingItem = _items.FirstOrDefault(i => i.ProductId == item.ProductId);
        if (existingItem != null)
        {
            _items.Remove(existingItem);
        }
        else if (_items.Count >= MaxItems)
        {
            throw new DomainRuleException($"An order cannot contain more than {MaxItems} items");
        }

        item.TakeTenantOf(this);
        _items.Add(item);
    }

    public OrderItem AddItem(int productId, string productName, int quantity, Money unitPrice, decimal gstRate = OrderItem.DefaultGstRate)
    {
        if (Status != OrderStatus.Pending)
            throw new DomainRuleException("Cannot add items to a non-pending order");

        ArgumentNullException.ThrowIfNull(unitPrice);

        EnsureCurrencyMatchesExistingItems(unitPrice.Currency);

        var item = new OrderItem(productId, productName, quantity, unitPrice, gstRate);
        EnsureOrderTotalWithinMaxAmount(item);

        var existingItem = _items.FirstOrDefault(i => i.ProductId == productId);
        if (existingItem != null)
            _items.Remove(existingItem);
        else if (_items.Count >= MaxItems)
            throw new DomainRuleException($"An order cannot contain more than {MaxItems} items");

        item.TakeTenantOf(this);
        _items.Add(item);
        return item;
    }

    // Checked before anything changes. Otherwise an over-limit total throws ArgumentOutOfRangeException later, during outbox capture, instead of a DomainRuleException here.
    private void EnsureOrderTotalWithinMaxAmount(OrderItem item)
    {
        var othersIncludingGst = _items
            .Where(existing => existing.ProductId != item.ProductId)
            .Sum(existing => existing.GetLineTotalIncludingGstAmount());

        if (othersIncludingGst + item.GetLineTotalIncludingGstAmount() > Money.MaxAmount)
            throw new DomainRuleException($"Adding product {item.ProductId} would take the order total including GST past the maximum supported value of {Money.MaxAmount}");
    }

    public void RemoveItem(int productId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);

        if (Status != OrderStatus.Pending)
            throw new DomainRuleException("Cannot remove items from a non-pending order");

        var item = _items.FirstOrDefault(i => i.ProductId == productId);
        if (item != null)
            _items.Remove(item);
    }

    public void UpdateStatus(OrderStatus newStatus)
    {
        if (!CanTransition(Status, newStatus))
            throw new DomainRuleException($"Cannot transition from {Status} to {newStatus}");

        var previousStatus = Status;
        Status = newStatus;
        RaiseDomainEvent(new OrderStatusChangedDomainEvent(this, previousStatus, newStatus));
    }

    public void Confirm()
    {
        if (_items.Count == 0)
            throw new DomainRuleException("Cannot confirm an order with no items");

        UpdateStatus(OrderStatus.Confirmed);
    }

    public void StartProcessing()
    {
        UpdateStatus(OrderStatus.Processing);
    }

    public void Ship()
    {
        UpdateStatus(OrderStatus.Shipped);
    }

    public void Deliver()
    {
        UpdateStatus(OrderStatus.Delivered);
    }

    public void Cancel()
    {
        if (Status == OrderStatus.Delivered)
            throw new DomainRuleException("Cannot cancel a delivered order");

        UpdateStatus(OrderStatus.Cancelled);
    }

    public Money GetTotalExcludingGst()
    {
        var firstCurrency = CurrencyOfItems();
        var total = _items.Sum(item => item.GetTotalPriceExcludingGst().Amount);
        return Money.Create(total, firstCurrency);
    }

    public Money GetTotalIncludingGst()
    {
        var firstCurrency = CurrencyOfItems();
        var total = _items.Sum(item => item.GetTotalPriceIncludingGst().Amount);
        return Money.Create(total, firstCurrency);
    }

    public Money GetTotalGstAmount()
    {
        var firstCurrency = CurrencyOfItems();
        var totalGst = _items.Sum(item => item.GetTotalGstAmount().Amount);
        return Money.Create(totalGst, firstCurrency);
    }

    internal override void RecordCreation()
    {
        // Runs during outbox capture, after the create handler has added the items, so an empty order is never saved.
        if (_items.Count == 0)
            throw new DomainRuleException("Cannot create an order with no items");

        RaiseDomainEvent(new OrderCreatedDomainEvent(this));
    }

    private string CurrencyOfItems() =>
        _items.Count == 0
            ? throw new DomainRuleException("An order with no items has no currency, so it has no total")
            : _items[0].UnitPriceExcludingGst.Currency;

    private void EnsureCurrencyMatchesExistingItems(string currency)
    {
        if (_items.Count == 0)
            return;

        var existingCurrency = _items[0].UnitPriceExcludingGst.Currency;
        if (!string.Equals(existingCurrency, currency, StringComparison.OrdinalIgnoreCase))
            throw new DomainRuleException("All order items must use the same currency");
    }

    public static bool IsFinal(OrderStatus status) => status is OrderStatus.Delivered or OrderStatus.Cancelled;

    public static bool CanTransition(OrderStatus currentStatus, OrderStatus newStatus)
    {
        return currentStatus switch
        {
            OrderStatus.Pending => newStatus == OrderStatus.Confirmed || newStatus == OrderStatus.Cancelled,
            OrderStatus.Confirmed => newStatus == OrderStatus.Processing || newStatus == OrderStatus.Cancelled,
            OrderStatus.Processing => newStatus == OrderStatus.Shipped || newStatus == OrderStatus.Cancelled,
            OrderStatus.Shipped => newStatus == OrderStatus.Delivered,
            OrderStatus.Delivered => false, // Cannot change from delivered
            OrderStatus.Cancelled => false, // Cannot change from cancelled
            _ => false
        };
    }

    internal static Order Reconstitute(Guid id, int customerId, DateTimeOffset orderDate, OrderStatus status, DateTimeOffset lastUpdated, List<OrderItem> items)
    {
        var order = new Order
        {
            Id = id,
            CustomerId = customerId,
            OwnerSubject = OwnershipDefaults.LegacyOwnerSubject,
            TenantId = OwnershipDefaults.LegacyTenantId,
            OrderDate = orderDate,
            Status = status,
            DateCreated = orderDate,
            LastUpdated = lastUpdated
        };
        order._items.AddRange(items);
        return order;
    }
}
