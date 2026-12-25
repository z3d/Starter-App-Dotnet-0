namespace StarterApp.Application.Infrastructure.Validation;

// Enum.Parse reads a number and a comma list, OR'd into one value, as well as a name; these read a name only and fail as Enum.Parse failed.
public static class EnumName
{
    public static TEnum Read<TEnum>(string value)
        where TEnum : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(value);
        return EnumNamesMiddleware.TryReadName<TEnum>(value, out var read) ? read : throw NotAName(value);
    }

    public static TEnum ReadExact<TEnum>(string value)
        where TEnum : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(value);
        return TryReadExact<TEnum>(value, out var read) ? read : throw NotAName(value);
    }

    public static bool TryReadExact<TEnum>(string? value, out TEnum result)
        where TEnum : struct, Enum
    {
        result = default;
        return Enum.GetNames<TEnum>().Contains(value, StringComparer.Ordinal) && EnumNamesMiddleware.TryReadName(value, out result);
    }

    private static ArgumentException NotAName(string value) => new($"Requested value '{value}' was not found.");
}
