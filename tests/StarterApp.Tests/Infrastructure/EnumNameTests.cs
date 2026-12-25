namespace StarterApp.Tests.Infrastructure;

public class EnumNameTests
{
    private enum Colour
    {
        Red,
        Green,
        DarkBlue,
    }

    [Theory]
    [InlineData("Green", Colour.Green)]
    [InlineData("green", Colour.Green)]
    [InlineData("DARKBLUE", Colour.DarkBlue)]
    public void Read_TakesANameInAnyCase(string text, object expected)
    {
        Assert.Equal((Colour)expected, EnumName.Read<Colour>(text));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("99")]
    [InlineData("Red,Green")]
    [InlineData(" Green")]
    [InlineData("Green ")]
    [InlineData(" 1")]
    [InlineData("Green,")]
    [InlineData("")]
    [InlineData("Purple")]
    public void Read_RefusesWhatIsNotOneName_AsEnumParseRefusedAnUnknownName(string text)
    {
        Assert.Throws<ArgumentException>(() => EnumName.Read<Colour>(text));
        Assert.Throws<ArgumentException>(() => EnumName.ReadExact<Colour>(text));
        Assert.False(EnumName.TryReadExact<Colour>(text, out var read));
        Assert.Equal(default, read);
    }

    [Fact]
    public void ReadExact_TakesOnlyTheNameAsWritten()
    {
        Assert.Equal(Colour.DarkBlue, EnumName.ReadExact<Colour>("DarkBlue"));
        Assert.True(EnumName.TryReadExact<Colour>("DarkBlue", out var read));
        Assert.Equal(Colour.DarkBlue, read);

        Assert.Throws<ArgumentException>(() => EnumName.ReadExact<Colour>("darkblue"));
        Assert.False(EnumName.TryReadExact<Colour>("darkblue", out _));
        Assert.False(EnumName.TryReadExact<Colour>(null, out _));
    }

    [Fact]
    public void ANullValue_IsRefusedAsEnumParseRefusedIt()
    {
        Assert.Throws<ArgumentNullException>(() => EnumName.Read<Colour>(null!));
        Assert.Throws<ArgumentNullException>(() => EnumName.ReadExact<Colour>(null!));
    }
}
