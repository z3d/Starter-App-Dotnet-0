namespace StarterApp.Tests.Domain;

// Holds the OwnershipDefaults cases a mutation run found unguarded.
public class OwnershipDefaultsGuardTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Validate_WithBlankOwnerSubject_IsRefused(string ownerSubject)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(() => OwnershipDefaults.Validate(ownerSubject, "tenant-1"));

        Assert.Equal("ownerSubject", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Validate_WithBlankTenantId_IsRefused(string tenantId)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(() => OwnershipDefaults.Validate("owner-1", tenantId));

        Assert.Equal("tenantId", exception.ParamName);
    }

    [Fact]
    public void Validate_WithBothValuesExactlyAtMaxLength_IsAccepted()
    {
        var ownerSubject = new string('o', OwnershipDefaults.MaxOwnerSubjectLength);
        var tenantId = new string('t', OwnershipDefaults.MaxTenantIdLength);

        var exception = Record.Exception(() => OwnershipDefaults.Validate(ownerSubject, tenantId));

        Assert.Null(exception);
    }

    [Fact]
    public void Validate_WithOwnerSubjectExceedingMaxLength_IsRefused()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            OwnershipDefaults.Validate(new string('o', OwnershipDefaults.MaxOwnerSubjectLength + 1), "tenant-1"));

        Assert.StartsWith($"Owner subject cannot exceed {OwnershipDefaults.MaxOwnerSubjectLength} characters", exception.Message, StringComparison.Ordinal);
        Assert.Equal("ownerSubject", exception.ParamName);
    }

    [Fact]
    public void Validate_WithTenantIdExceedingMaxLength_IsRefused()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            OwnershipDefaults.Validate("owner-1", new string('t', OwnershipDefaults.MaxTenantIdLength + 1)));

        Assert.StartsWith($"Tenant id cannot exceed {OwnershipDefaults.MaxTenantIdLength} characters", exception.Message, StringComparison.Ordinal);
        Assert.Equal("tenantId", exception.ParamName);
    }
}
