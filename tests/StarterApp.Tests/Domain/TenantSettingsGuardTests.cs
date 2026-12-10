namespace StarterApp.Tests.Domain;

// Holds the TenantSettings cases a mutation run found unguarded.
public class TenantSettingsGuardTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_WithBlankTenantId_IsRefused(string tenantId)
    {
        Assert.ThrowsAny<ArgumentException>(() => new TenantSettings(tenantId, "sky", "admin"));
    }

    [Fact]
    public void Constructor_WithTenantIdExactlyAtMaxLength_IsAccepted()
    {
        var tenantId = new string('t', OwnershipDefaults.MaxTenantIdLength);

        var settings = new TenantSettings(tenantId, "sky", "admin");

        Assert.Equal(tenantId, settings.TenantId);
    }

    [Fact]
    public void Constructor_WithTenantIdExceedingMaxLength_IsRefused()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new TenantSettings(new string('t', OwnershipDefaults.MaxTenantIdLength + 1), "sky", "admin"));

        Assert.StartsWith($"Tenant id cannot exceed {OwnershipDefaults.MaxTenantIdLength} characters", exception.Message, StringComparison.Ordinal);
        Assert.Equal("tenantId", exception.ParamName);
    }

    [Fact]
    public void ChoosePalette_WithANameThatIsNotAPalette_SaysWhatAPaletteIs()
    {
        var settings = new TenantSettings("tenant-1", "sky", "admin");

        var exception = Assert.Throws<ArgumentException>(() => settings.ChoosePalette("Sky Blue", "admin"));

        Assert.StartsWith("A palette is a lower-case name of letters, digits and hyphens", exception.Message, StringComparison.Ordinal);
        Assert.Equal("palette", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void ChoosePalette_WithBlankSubject_IsRefusedAndChangesNothing(string updatedBy)
    {
        var settings = new TenantSettings("tenant-1", "sky", "admin");

        Assert.ThrowsAny<ArgumentException>(() => settings.ChoosePalette("coral", updatedBy));

        Assert.Equal("sky", settings.Palette);
        Assert.Equal("admin", settings.UpdatedBy);
    }

    [Fact]
    public void ChoosePalette_WithSubjectExactlyAtMaxLength_IsAccepted()
    {
        var settings = new TenantSettings("tenant-1", "sky", "admin");
        var updatedBy = new string('s', OwnershipDefaults.MaxOwnerSubjectLength);

        settings.ChoosePalette("coral", updatedBy);

        Assert.Equal("coral", settings.Palette);
        Assert.Equal(updatedBy, settings.UpdatedBy);
    }

    [Fact]
    public void ChoosePalette_WithSubjectExceedingMaxLength_IsRefusedAndChangesNothing()
    {
        var settings = new TenantSettings("tenant-1", "sky", "admin");

        var exception = Assert.Throws<ArgumentException>(() =>
            settings.ChoosePalette("coral", new string('s', OwnershipDefaults.MaxOwnerSubjectLength + 1)));

        Assert.StartsWith($"Subject cannot exceed {OwnershipDefaults.MaxOwnerSubjectLength} characters", exception.Message, StringComparison.Ordinal);
        Assert.Equal("updatedBy", exception.ParamName);
        Assert.Equal("sky", settings.Palette);
        Assert.Equal("admin", settings.UpdatedBy);
    }

}
