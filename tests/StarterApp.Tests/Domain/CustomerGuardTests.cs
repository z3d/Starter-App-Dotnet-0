namespace StarterApp.Tests.Domain;

// Holds the Customer cases a mutation run found unguarded.
public class CustomerGuardTests
{
    private const string Owner = "owner-7";
    private const string Tenant = "tenant-7";
    private static readonly Email TestEmail = Email.Create("john@example.com");

    [Theory]
    [InlineData("", Tenant)]
    [InlineData(Owner, " ")]
    public void Constructor_WithBlankOwnerOrTenant_IsRefused(string ownerSubject, string tenantId)
    {
        Assert.ThrowsAny<ArgumentException>(() => new Customer("John Doe", TestEmail, ownerSubject, tenantId));
    }

    [Fact]
    public void Constructor_KeepsTheOwnerAndTenantItWasGiven()
    {
        var customer = new Customer("John Doe", TestEmail, Owner, Tenant);

        Assert.Equal(Owner, customer.OwnerSubject);
        Assert.Equal(Tenant, customer.TenantId);
    }

    [Fact]
    public void Constructor_WithNameExactlyAtMaxLength_IsAccepted()
    {
        var name = new string('c', Customer.MaxNameLength);

        var customer = TestEntities.Customer(name, TestEmail);

        Assert.Equal(name, customer.Name);
    }

    [Fact]
    public void UpdateDetails_WithNameExceedingMaxLength_IsRefusedAndChangesNothing()
    {
        var customer = TestEntities.Customer("John Doe", TestEmail);

        var exception = Assert.Throws<ArgumentException>(() =>
            customer.UpdateDetails(new string('c', Customer.MaxNameLength + 1), Email.Create("jane@example.com")));

        Assert.StartsWith($"Customer name cannot exceed {Customer.MaxNameLength} characters", exception.Message, StringComparison.Ordinal);
        Assert.Equal("John Doe", customer.Name);
        Assert.Equal(TestEmail, customer.Email);
    }

}
