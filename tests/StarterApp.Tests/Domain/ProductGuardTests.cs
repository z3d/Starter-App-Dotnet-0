namespace StarterApp.Tests.Domain;

// Holds the Product cases a mutation run found unguarded.
public class ProductGuardTests
{
    private const string Owner = "owner-7";
    private const string Tenant = "tenant-7";
    private static readonly Money Price = Money.Create(9.99m, "USD");

    private static string Refused(Action act) => Assert.Throws<DomainRuleException>(act).Message;

    [Theory]
    [InlineData("", Tenant)]
    [InlineData(Owner, " ")]
    public void Constructor_WithBlankOwnerOrTenant_IsRefused(string ownerSubject, string tenantId)
    {
        Assert.ThrowsAny<ArgumentException>(() => new Product("Widget", "A widget", Price, 1, ownerSubject, tenantId));
    }

    [Fact]
    public void Constructor_KeepsTheOwnerAndTenantItWasGiven()
    {
        var product = new Product("Widget", "A widget", Price, 1, Owner, Tenant);

        Assert.Equal(Owner, product.OwnerSubject);
        Assert.Equal(Tenant, product.TenantId);
    }

    [Fact]
    public void Constructor_WithNameAndDescriptionExactlyAtMaxLength_IsAccepted()
    {
        var name = new string('n', Product.MaxNameLength);
        var description = new string('d', Product.MaxDescriptionLength);

        var product = TestEntities.Product(name, description);

        Assert.Equal(name, product.Name);
        Assert.Equal(description, product.Description);
    }

    [Fact]
    public void Constructor_WithDescriptionExceedingMaxLength_IsRefused()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            TestEntities.Product(description: new string('d', Product.MaxDescriptionLength + 1)));

        Assert.StartsWith($"Product description cannot exceed {Product.MaxDescriptionLength} characters", exception.Message, StringComparison.Ordinal);
        Assert.Equal("description", exception.ParamName);
    }

    [Fact]
    public void Constructor_WithNoDescription_StoresAnEmptyOne()
    {
        var product = TestEntities.Product(description: null);

        Assert.Equal(string.Empty, product.Description);
    }

    [Fact]
    public void Constructor_WithACurrencyOfMoreDecimalPlacesThanAPriceStores_IsRefused()
    {
        var message = Refused(() => TestEntities.Product(price: Money.Create(1.000m, "BHD")));

        Assert.Equal($"BHD has more decimal places than a product price stores ({Product.PriceDecimalPlaces})", message);
    }

    [Fact]
    public void UpdateDetails_WithNameExceedingMaxLength_IsRefusedAndChangesNothing()
    {
        var product = TestEntities.Product("Widget");

        var exception = Assert.Throws<ArgumentException>(() =>
            product.UpdateDetails(new string('n', Product.MaxNameLength + 1), "New description", Price));

        Assert.StartsWith($"Product name cannot exceed {Product.MaxNameLength} characters", exception.Message, StringComparison.Ordinal);
        Assert.Equal("Widget", product.Name);
        Assert.Equal("Default Description", product.Description);
    }

    [Fact]
    public void UpdateDetails_WithNoDescription_StoresAnEmptyOne()
    {
        var product = TestEntities.Product();

        product.UpdateDetails("Widget", null, Price);

        Assert.Equal(string.Empty, product.Description);
    }

    [Fact]
    public void UpdateStock_DownToExactlyZero_IsAccepted()
    {
        var product = TestEntities.Product(stock: 10);

        product.UpdateStock(-10);

        Assert.Equal(0, product.Stock);
    }

    [Fact]
    public void UpdateStock_BelowZero_IsRefusedAndChangesNothing()
    {
        var product = TestEntities.Product(stock: 10);

        var message = Refused(() => product.UpdateStock(-11));

        Assert.Equal("Cannot reduce stock below zero", message);
        Assert.Equal(10, product.Stock);
    }

}
