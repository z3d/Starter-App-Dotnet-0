namespace StarterApp.Tests.Domain;

// Holds the OrderItem cases a mutation run found unguarded.
public class OrderItemGuardTests
{
    private static readonly Guid TestOrderId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Constructor_WithEmptyOrderId_SaysWhy()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new OrderItem(Guid.Empty, 1, "Product 1", 1, Money.Create(10.00m, "USD")));

        Assert.StartsWith("OrderId must not be Guid.Empty", exception.Message, StringComparison.Ordinal);
        Assert.Equal("orderId", exception.ParamName);
    }

    [Fact]
    public void AnItemThatHasNotJoinedAnOrder_HasNoTenant()
    {
        var item = new OrderItem(TestOrderId, 1, "Product 1", 1, Money.Create(10.00m, "USD"));

        Assert.Equal(string.Empty, item.TenantId);
    }

    [Fact]
    public void GetLineTotalIncludingGstAmount_MultipliesTheUnitPriceWithGstByTheQuantity()
    {
        var item = new OrderItem(TestOrderId, 1, "Product 1", 2, Money.Create(10.00m, "USD"), 0.10m);

        Assert.Equal(22.00m, item.GetLineTotalIncludingGstAmount());
    }
}
