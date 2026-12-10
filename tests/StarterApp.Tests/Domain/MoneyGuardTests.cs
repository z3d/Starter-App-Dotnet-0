namespace StarterApp.Tests.Domain;

// Holds the Money cases a mutation run found unguarded.
public class MoneyGuardTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void MinorUnits_WithBlankCurrency_IsRefused(string currency)
    {
        Assert.ThrowsAny<ArgumentException>(() => Money.MinorUnits(currency));
    }

    [Fact]
    public void ToString_ShowsTheAmountThenTheCurrency()
    {
        var money = Money.Create(10.50m, "usd");

        Assert.Equal($"{10.50m} USD", money.ToString());
    }
}
