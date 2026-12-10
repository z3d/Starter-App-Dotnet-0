namespace StarterApp.Tests.Domain;

// Holds the Email cases a mutation run found unguarded.
public class EmailGuardTests
{
    private const string Domain = "@example.com";

    private static string AddressOfLength(int length) => new string('a', length - Domain.Length) + Domain;

    [Fact]
    public void Create_WithAddressExactlyAtMaxLength_IsAccepted()
    {
        var address = AddressOfLength(Email.MaxEmailLength);

        var email = Email.Create(address);

        Assert.Equal(address, email.Value);
    }

    [Fact]
    public void Create_WithAddressOnePastMaxLength_SaysItIsTooLong()
    {
        var exception = Assert.Throws<ArgumentException>(() => Email.Create(AddressOfLength(Email.MaxEmailLength + 1)));

        Assert.StartsWith($"Email cannot exceed {Email.MaxEmailLength} characters", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void IsValidAddress_AtMaxLength_IsTrueAndOnePastIt_IsFalse()
    {
        Assert.True(Email.IsValidAddress(AddressOfLength(Email.MaxEmailLength)));
        Assert.False(Email.IsValidAddress(AddressOfLength(Email.MaxEmailLength + 1)));
    }

    [Theory]
    [InlineData("john@example.com", true)]
    [InlineData("invalid-email", false)]
    [InlineData("John Doe <john@example.com>", false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public void IsValidAddress_NeedsEveryConditionToHold(string? address, bool expected)
    {
        Assert.Equal(expected, Email.IsValidAddress(address));
    }
}
