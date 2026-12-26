using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

#if DBMIGRATOR
namespace StarterApp.DbMigrator.Masks;
#else
namespace StarterApp.ServiceDefaults.Payloads;
#endif

// Runs on every text payload before it is archived, audited or logged. The archive's full-body rule stops short of secrets, which have no audit value, and of tax numbers, which are recorded only where the law needs them.
// It runs before sign-in and before the rate limiter, on text anybody sends, so nothing in it may cost more than the length of the text: what stands around a number is looked at in a window of a fixed size, and a pattern that repeats without a limit is NonBacktracking (PayloadPatternCostTests).
public static partial class PayloadSecretMasker
{
    private const int Window = 48;
    private const int LongestLabel = 64;
    private const int ShortestName = 3;

    public const string Mask = "***SECRET***";
    public const string TaxNumberMask = "***TAXNUM***";
    private const string QuotedMask = $"\"{Mask}\"";
    private const string QuotedTaxNumberMask = $"\"{TaxNumberMask}\"";

    private static readonly string[] SecretNameParts =
    [
        "password", "passwd", "passphrase", "passcode", "secret", "token", "apikey", "privatekey",
        "onetimecode", "onetimepassword", "verificationcode", "cardnumber", "creditcard", "securitycode"
    ];

    private static readonly JsonSerializerOptions WriteOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly HashSet<string> SecretNames = new(StringComparer.Ordinal)
    {
        "otp", "pin", "pan", "cvv", "cvv2", "cvc", "authorization"
    };

    // An ABN is on a public register and is not here.
    private static readonly string[] TaxNumberNameParts =
    [
        "taxfilenumber", "taxfileno", "taxidentificationnumber", "taxidentificationno", "taxpayeridentification", "taxpayernumber", "taxpayerreference",
        "taxreferencenumber", "taxreferenceno", "incometaxnumber", "incometaxreference", "socialsecuritynumber", "nationalinsurancenumber"
    ];

    private static readonly string[] TaxNumberNameEndings = ["tfn", "taxid", "taxnumber", "taxno"];

    private static readonly HashSet<string> TaxNumberNames = new(StringComparer.Ordinal)
    {
        "tfns", "tin", "tins", "ssn", "itin", "nino", "utr", "irdnumber", "taxreference", "taxidentifier"
    };

    // A number whose name says what it is, and that it is no tax number, is not tried against the check digit: one in eleven would pass.
    private static readonly string[] OtherNumberNameParts =
    [
        "account", "bsb", "phone", "mobile", "abn", "acn", "reference", "receipt", "postcode", "amount", "balance", "payid", "hash", "sha256"
    ];

    // The same for a bare JSON number, which is more often a count or a sum.
    private static readonly string[] CountNameParts =
    [
        "count", "total", "size", "length", "bytes", "version", "sequence", "price", "fee", "cost", "limit", "income", "interest", "value", "quantity", "duration", "seconds", "ticks", "id"
    ];

    [Flags]
    private enum NameSays
    {
        Nothing = 0,
        Secret = 1,
        TaxNumber = 2,
        AnotherNumber = 4,
        Count = 8,
    }

    // The name of a tax number held whole; "tfnWithheld" and "taxIdentifierEnding" are not one.
    public static bool IsTaxNumberName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Says(name).HasFlag(NameSays.TaxNumber);
    }

    public static bool IsSecretName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Says(name).HasFlag(NameSays.Secret);
    }

    // Asked of every name in a body, so it leaves nothing behind for one of an ordinary length.
    private static NameSays Says(ReadOnlySpan<char> name)
    {
        if (name.Length < ShortestName)
            return name.Equals("id", StringComparison.OrdinalIgnoreCase) ? NameSays.Count : NameSays.Nothing;
        var letters = name.Length <= 256 ? stackalloc char[name.Length] : new char[name.Length];
        var length = 0;
        foreach (var letter in name)
            if (char.IsLetterOrDigit(letter))
                letters[length++] = char.ToLowerInvariant(letter);
        ReadOnlySpan<char> plain = letters[..length];

        var says = NameSays.Nothing;
        if (SecretNames.GetAlternateLookup<ReadOnlySpan<char>>().Contains(plain) || HasAny(plain, SecretNameParts))
            says |= NameSays.Secret;
        // What says that it is masked already, and the id of a business for the tax on sales, which is printed on its invoices.
        if (!plain.StartsWith("masked", StringComparison.Ordinal) && !plain.EndsWith("masked", StringComparison.Ordinal) && !plain.EndsWith("salestaxid", StringComparison.Ordinal)
            && (TaxNumberNames.GetAlternateLookup<ReadOnlySpan<char>>().Contains(plain) || EndsWithAny(plain, TaxNumberNameParts) || (plain.EndsWith("field", StringComparison.Ordinal) && EndsWithAny(plain[..^5], TaxNumberNameParts)) || EndsWithAny(plain, TaxNumberNameEndings)))
            says |= NameSays.TaxNumber;
        if (HasAny(plain, OtherNumberNameParts))
            says |= NameSays.AnotherNumber;
        if (EndsWithAny(plain, CountNameParts))
            says |= NameSays.Count;
        return says;
    }

    private static bool HasAny(ReadOnlySpan<char> name, string[] parts)
    {
        foreach (var part in parts)
            if (name.Contains(part, StringComparison.Ordinal))
                return true;
        return false;
    }

    private static bool EndsWithAny(ReadOnlySpan<char> name, string[] parts)
    {
        foreach (var part in parts)
            if (name.EndsWith(part, StringComparison.Ordinal))
                return true;
        return false;
    }

    public const string LeftOut = "[left out: it could not be read to mask what is private in it]";
    public const string RestLeftOut = "[the value it was cut in is left out: half of one cannot be read to mask what is private in it]";
    public const string RestMasked = "[a secret's name stood before a value with no end, so all that came after it is masked]";

    private const int DeepestRead = 64;

    // JSON in a string, in a string of it: no body here holds one deeper, and each is read again whole.
    private const int DeepestString = 4;

    // A string inside a body may be JSON itself. One that only looks it costs an exception to find out, and a body can hold a quarter of a million; after these the rest are read as the text they most likely are.
    private const int MostFalseStarts = 100;

    public static string MaskPayload(string payload) => TryMaskPayload(payload, out var masked) ? masked : LeftOut;

    public static bool TryMaskPayload(string payload, out string masked) => TryMaskPayload(payload, out masked, out _);

    // False for a body nested deeper than is read, which cannot be masked: the caller keeps it out whole and says so. isCut: the capture stopped at its size limit, so the value it was in is half a value and is dropped. Nothing else is ever shortened: a note that begins like JSON is a note.
    // leftOut says what is missing, and is null when nothing is. It never throws, since a request waits on it, and it reads the body once: what it costs, in time and in memory, is a few times the body and no more, however it was made (PayloadCostTests).
    public static bool TryMaskPayload(string payload, out string masked, out string? leftOut, bool isCut = false)
    {
        masked = payload;
        leftOut = null;
        if (string.IsNullOrEmpty(payload))
            return true;

        try
        {
            var reading = new Reading();
            var marks = 0;
            while (marks < payload.Length && payload[marks] == '\uFEFF')
                marks++;
            var body = marks == 0 ? payload : payload[marks..];
            var read = MaskWhole(body, isCut, reading);
            if (reading.IsTooDeep)
            {
                masked = leftOut = LeftOut;
                return false;
            }

            if (!string.Equals(read, body, StringComparison.Ordinal))
                masked = marks == 0 ? read : string.Concat(payload.AsSpan(0, marks), read);
            leftOut = reading.IsShortened ? RestLeftOut : reading.HasNoEnd ? RestMasked : null;
            return true;
        }
        catch (Exception unreadable) when (unreadable is not OutOfMemoryException)
        {
            masked = leftOut = LeftOut;
            return false;
        }
    }

    private sealed class Reading
    {
        public int FalseStarts { get; set; }
        public bool IsTooDeep { get; set; }
        public bool IsShortened { get; set; }
        public bool HasNoEnd { get; set; }

        // One for the body and one for each string in a string, used again for every string at that depth: a body can hold a hundred thousand.
        public Bench?[] Benches { get; } = new Bench?[DeepestString + 1];
    }

    private sealed class Bench
    {
        public byte[] Bytes = [];
        public readonly Frame[] Open = new Frame[DeepestRead + 1];
        public readonly List<Edit> Edits = [];
        public readonly List<(int Start, int End)> Numbers = [];

        public Span<byte> Hold(string text)
        {
            Edits.Clear();
            Numbers.Clear();
            Open[0] = default;
            var most = System.Text.Encoding.UTF8.GetByteCount(text);
            if (Bytes.Length < most)
                Bytes = new byte[most];
            return Bytes.AsSpan(0, System.Text.Encoding.UTF8.GetBytes(text, Bytes));
        }
    }

    private static string MaskWhole(string text, bool isCut, Reading reading)
    {
        if (text.Length == 0)
            return text;
        if (MayBeJson(text) && MaskJson(text, isCut, 0, reading) is { } masked)
            return masked;
        if (IsDeeperThan(text, DeepestRead) && text.AsSpan().TrimStart()[0] is '{' or '[')
        {
            reading.IsTooDeep = true;
            return text;
        }

        // Half a number has no check digit and may be too short to be known for one.
        var end = text.Length;
        if (isCut)
            while (end > 0 && text.Length - end < LongestLabel && (char.IsDigit(text[end - 1]) || text[end - 1] is ' ' or '\u00A0' or '-' or '.' or '/'))
                end--;
        reading.IsShortened = end < text.Length;
        return MaskText(end < text.Length ? text[..end] : text, tryCheckDigits: true, reading);
    }

    // A value to take the place of another: where it stands in the bytes, and what is written there.
    private readonly record struct Edit(int Start, int End, string With);

    private struct Frame
    {
        public bool IsObject;

        // Of the field a list is in, which says what its numbers are.
        public NameSays Says;

        // {"kind":"TFN","reference":"123456782"}: the word is beside the number, in a field of its own, before it or after.
        public bool IsAboutATaxNumber;

        // Where its numbers that stand alone begin among those of all that is open.
        public int FirstNumber;
    }

    // One pass over the bytes. What is private is noted by its place and written over at the end, so everything else keeps its bytes. Null when it is no JSON.
    private static string? MaskJson(string text, bool isCut, int inStrings, Reading reading)
    {
        var bench = reading.Benches[inStrings] ??= new Bench();
        ReadOnlySpan<byte> bytes = bench.Hold(text);
        var json = new Utf8JsonReader(bytes, isFinalBlock: !isCut, new JsonReaderState(new JsonReaderOptions { MaxDepth = DeepestRead }));
        var (open, edits, numbers) = (bench.Open, bench.Edits, bench.Numbers);
        var depth = 0;
        var says = NameSays.Nothing;
        var whole = 0;
        try
        {
            while (json.Read())
            {
                var start = (int)json.TokenStartIndex;
                switch (json.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        says = Says(json);
                        continue;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        Close(open[depth--], numbers, edits);
                        break;
                    case JsonTokenType.StartObject or JsonTokenType.StartArray when !says.HasFlag(NameSays.Secret) && !says.HasFlag(NameSays.TaxNumber):
                        open[++depth] = new Frame { IsObject = json.TokenType == JsonTokenType.StartObject, Says = says, FirstNumber = numbers.Count };
                        break;
                    default:
                        if (says.HasFlag(NameSays.Secret) || (says.HasFlag(NameSays.TaxNumber) && MayHoldANumber(json)))
                        {
                            // Masked itself, it still says what the number beside it is.
                            if (json.TokenType == JsonTokenType.String && json.ValueSpan.Length is >= ShortestName and <= LongestLabel)
                                open[depth].IsAboutATaxNumber |= IsATaxWord(Text(json.ValueSpan, json.ValueIsEscaped));
                            var isPassed = TryPass(ref json);
                            edits.Add(new Edit(start, isPassed ? (int)json.BytesConsumed : bytes.Length, says.HasFlag(NameSays.Secret) ? QuotedMask : QuotedTaxNumberMask));
                            if (!isPassed)
                            {
                                reading.IsShortened = true;
                                whole = bytes.Length;
                                goto cut;
                            }
                        }
                        else
                        {
                            MaskValue(json, says, ref open[depth], edits, numbers, inStrings, reading);
                        }

                        break;
                }

                whole = (int)json.BytesConsumed;
                says = open[depth] is { IsObject: false } list ? list.Says : NameSays.Nothing;
            }
        }
        catch (JsonException)
        {
            return null;
        }

    cut:
        // A note that opens with a quotation mark, and not half a string: one with an escape may hide a name in it, and is left out.
        if (whole == 0 && !text.Contains('\\', StringComparison.Ordinal) && text.AsSpan().TrimStart()[0] == '"')
            return null;
        // The value it was cut in is not there; what is open stays open, so nobody takes it for the whole.
        while (depth > 0)
            Close(open[depth--], numbers, edits);
        var kept = isCut ? whole : bytes.Length;
        reading.IsShortened |= kept < bytes.Length;
        return edits.Count == 0 && kept == bytes.Length ? text : Written(bytes[..kept], edits);
    }

    private static void Close(Frame frame, List<(int Start, int End)> numbers, List<Edit> edits)
    {
        if (frame.IsAboutATaxNumber)
            for (var index = frame.FirstNumber; index < numbers.Count; index++)
                edits.Add(new Edit(numbers[index].Start, numbers[index].End, QuotedTaxNumberMask));
        numbers.RemoveRange(frame.FirstNumber, numbers.Count - frame.FirstNumber);
    }

    // To the end of this value, a list or an object whole. False when the text ends first.
    private static bool TryPass(ref Utf8JsonReader json)
    {
        if (json.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray))
            return true;
        var outside = json.CurrentDepth;
        while (json.Read())
            if (json.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray && json.CurrentDepth == outside)
                return true;
        return false;
    }

    private static void MaskValue(in Utf8JsonReader json, NameSays says, ref Frame frame, List<Edit> edits, List<(int Start, int End)> numbers, int inStrings, Reading reading)
    {
        var (start, end) = ((int)json.TokenStartIndex, (int)json.BytesConsumed);
        if (json.TokenType == JsonTokenType.Number)
        {
            if (json.ValueSpan.Length is < 8 or > 9 || json.ValueSpan.ContainsAnyExceptInRange((byte)'0', (byte)'9'))
                return;
            Span<char> digits = stackalloc char[json.ValueSpan.Length];
            System.Text.Encoding.ASCII.GetChars(json.ValueSpan, digits);
            if (IsABareTaxNumber(digits, says))
                edits.Add(new Edit(start, end, QuotedTaxNumberMask));
            else
                numbers.Add((start, end));
            return;
        }

        if (json.TokenType != JsonTokenType.String || json.ValueSpan.Length < ShortestName)
            return;
        // Letters and plain marks alone: it can say that a number beside it is one, and hold nothing itself.
        var isPlain = !json.ValueSpan.ContainsAnyExcept(HoldsNothing);
        if (isPlain)
        {
            if (frame.IsAboutATaxNumber || json.ValueSpan.Length > LongestLabel)
                return;
            Span<char> word = stackalloc char[LongestLabel];
            frame.IsAboutATaxNumber = IsATaxWord(word[..System.Text.Encoding.ASCII.GetChars(json.ValueSpan, word)]);
            return;
        }

        var text = Text(json.ValueSpan, json.ValueIsEscaped);
        frame.IsAboutATaxNumber |= text.Length <= LongestLabel && IsATaxWord(text);
        var masked = (inStrings < DeepestString && reading.FalseStarts < MostFalseStarts && MayBeJson(text) && IsClosed(text) ? InnerJson(text, inStrings, reading) : null)
            ?? MaskText(text, tryCheckDigits: !says.HasFlag(NameSays.AnotherNumber), reading);
        if (!string.Equals(masked, text, StringComparison.Ordinal))
            edits.Add(new Edit(start, end, masked switch { TaxNumberMask => QuotedTaxNumberMask, Mask => QuotedMask, _ => JsonSerializer.Serialize(masked, WriteOptions) }));
        else if (text.Length <= LongestLabel && NumberAloneRegex().IsMatch(text))
            numbers.Add((start, end));
    }

    private static bool IsATaxWord(ReadOnlySpan<char> said) => TaxWordAlone.IsMatch(said) && !Denied.IsMatch(said);

    private static string? InnerJson(string text, int inStrings, Reading reading)
    {
        var masked = MaskJson(text, isCut: false, inStrings + 1, reading);
        if (masked is null)
            reading.FalseStarts++;
        return masked;
    }

    // Null, empty, true and false say whether a number was given, and are kept.
    private static bool MayHoldANumber(in Utf8JsonReader json) => json.TokenType switch
    {
        JsonTokenType.Null or JsonTokenType.True or JsonTokenType.False => false,
        JsonTokenType.String => json.ValueSpan.Length > 0 && !json.ValueSpan.SequenceEqual("***TAXNUM***"u8),
        _ => true,
    };

    private static readonly System.Buffers.SearchValues<byte> HoldsNothing = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz !#$%&'()*+,-./:;<>?@]^_`|}~\t"u8);

    private static NameSays Says(in Utf8JsonReader json)
    {
        var raw = json.ValueSpan;
        if (json.ValueIsEscaped || raw.Length > 256)
            return Says(Text(raw, json.ValueIsEscaped));
        Span<char> name = stackalloc char[256];
        return Says(name[..System.Text.Encoding.UTF8.GetChars(raw, name)]);
    }

    // Half a surrogate pair and an escape that is none are read as the character for what cannot be read, so no body is lost for one.
    private static string Text(ReadOnlySpan<byte> raw, bool isEscaped)
    {
        var text = System.Text.Encoding.UTF8.GetString(raw);
        if (!isEscaped)
            return text;
        var letters = new System.Text.StringBuilder(text.Length);
        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] != '\\' || at + 1 == text.Length)
            {
                letters.Append(text[at]);
                continue;
            }

            at++;
            if (text[at] == 'u' && at + 4 < text.Length && ushort.TryParse(text.AsSpan(at + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
            {
                letters.Append((char)code);
                at += 4;
            }
            else
            {
                letters.Append(text[at] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', _ => text[at] });
            }
        }

        return letters.ToString();
    }

    private static string Written(ReadOnlySpan<byte> bytes, List<Edit> edits)
    {
        edits.Sort(static (one, other) => one.Start.CompareTo(other.Start));
        var length = bytes.Length;
        foreach (var edit in edits)
            length += System.Text.Encoding.UTF8.GetByteCount(edit.With) - (edit.End - edit.Start);
        var written = new byte[length];
        var (from, to) = (0, 0);
        foreach (var edit in edits)
        {
            bytes[from..edit.Start].CopyTo(written.AsSpan(to));
            to += edit.Start - from;
            to += System.Text.Encoding.UTF8.GetBytes(edit.With, written.AsSpan(to));
            from = edit.End;
        }

        bytes[from..].CopyTo(written.AsSpan(to));
        return System.Text.Encoding.UTF8.GetString(written);
    }

    private static bool MayBeJson(ReadOnlySpan<char> text)
    {
        text = text.TrimStart();
        if (text.Length == 0 || text[0] is not ('{' or '[' or '"'))
            return false;
        var inside = text[1..].TrimStart();
        return text[0] switch
        {
            '"' => true,
            '{' => inside.Length == 0 || inside[0] is '"' or '}',
            _ => inside.Length == 0 || inside[0] is '"' or '{' or '[' or ']' or '-' || char.IsAsciiDigit(inside[0]) || inside.StartsWith("true") || inside.StartsWith("false") || inside.StartsWith("null"),
        };
    }

    private static bool IsClosed(ReadOnlySpan<char> text)
    {
        text = text.Trim();
        return text.Length > 1 && text[^1] == (text[0] switch { '{' => '}', '[' => ']', _ => '"' });
    }

    private static bool IsDeeperThan(ReadOnlySpan<char> json, int most)
    {
        var depth = 0;
        var inText = false;
        for (var index = 0; index < json.Length; index++)
        {
            if (inText && json[index] == '\\')
                index++;
            else if (json[index] == '"')
                inText = !inText;
            else if (!inText && json[index] is '{' or '[' && ++depth > most)
                return true;
            else if (!inText && json[index] is '}' or ']')
                depth--;
        }

        return false;
    }

    // A number that stands alone under a name, as in a log's property.
    public static bool IsATaxNumber(string name, string number)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(number);
        var says = Says(name);
        return says.HasFlag(NameSays.TaxNumber) || (number.Length is 8 or 9 && !number.AsSpan().ContainsAnyExceptInRange('0', '9') && IsABareTaxNumber(number, says));
    }

    private static bool IsABareTaxNumber(ReadOnlySpan<char> digits, NameSays says) =>
        !says.HasFlag(NameSays.AnotherNumber) && !says.HasFlag(NameSays.Count) && IsTaxFileNumber(digits);

    // Digits and letters of a full-width keyboard, any script's digits, and every space but a line's end are read as the plain ones they stand for. A text with none is handed on as it is.
    private static string Plain(string text) =>
        text.Any(c => c > '\u007F' && PlainOf(c) != c)
            ? string.Create(text.Length, text, static (plain, source) =>
            {
                for (var index = 0; index < source.Length; index++)
                    plain[index] = PlainOf(source[index]);
            })
            : text;

    private static char PlainOf(char c) =>
        c <= '\u007F' ? c
        : c is >= '\uFF01' and <= '\uFF5E' ? (char)(c - 0xFEE0)
        : char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c))
        // A space of another width, a no-break space, and those of no width at all.
        : c is (>= '\u200B' and <= '\u200D') or '\u2060' or '\uFEFF' || char.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator ? ' '
        : c;

    // \u0022 is how the serialiser writes a quote inside a string, with twice the backslashes in a string of a string. It is read as the quote it is with the backslashes it would have; a text with nothing private in it is still handed on as it was.
    private static string WithPlainQuotes(string text)
    {
        var at = text.IndexOf("\\u0022", StringComparison.Ordinal);
        if (at < 0)
            return text;
        var plain = new System.Text.StringBuilder(text.Length);
        var kept = 0;
        for (; at >= 0; at = text.IndexOf("\\u0022", kept, StringComparison.Ordinal))
        {
            var slashes = BackslashesBefore(text, at + 1);
            plain.Append(text, kept, at + 1 - kept).Append('\\', (slashes & -slashes) - 1).Append('"');
            kept = at + 6;
        }

        return plain.Append(text, kept, text.Length - kept).ToString();
    }

    private static string MaskText(string text, bool tryCheckDigits, Reading reading)
    {
        var plain = WithPlainQuotes(Plain(text));
        var masked = MaskPlainText(plain, tryCheckDigits, reading);
        return masked == plain ? text : masked;
    }

    private static string MaskPlainText(string text, bool tryCheckDigits, Reading reading)
    {
        var masked = Written(MaskQuotedPairs(text, reading), SecretPair, static (_, found) =>
        {
            var equals = found.IndexOf('=');
            var name = found[0] is '?' or '&' || char.IsWhiteSpace(found[0]) ? found[1..equals] : found[..equals];
            var says = Says(name);
            return says.HasFlag(NameSays.Secret) ? (equals + 1, Mask) : says.HasFlag(NameSays.TaxNumber) && equals + 1 < found.Length ? (equals + 1, TaxNumberMask) : null;
        });
        masked = Written(masked, CardNumberRegex(), static (_, found) => IsLuhnValid(found) ? (0, Mask) : null);
        return MaskPlainTaxNumbers(masked, tryCheckDigits);
    }

    // "name": value wherever it stands in a text: in JSON that is cut or goes wrong, after "data:", or inside a string of it, where each quote has a backslash or more before it. The value may be a string, a number, a list or an object; one with no end goes to the end of the text, and a string to the end of its line.
    // It reads the text once: a name is at most 64 letters, and after a value it goes on behind it.
    private static string MaskQuotedPairs(string text, Reading reading)
    {
        System.Text.StringBuilder? masked = null;
        var kept = 0;
        Span<char> letters = stackalloc char[LongestLabel + 1];
        for (var at = text.IndexOf('"', StringComparison.Ordinal); at >= 0; at = at + 1 < text.Length ? text.IndexOf('"', at + 1) : -1)
        {
            var level = BackslashesBefore(text, at);
            if (!TryReadName(text, at + 1, level, letters, out var length, out var value))
                continue;
            var says = Says(letters[..length]);
            var mask = says.HasFlag(NameSays.Secret) ? Mask : says.HasFlag(NameSays.TaxNumber) ? TaxNumberMask : null;
            if (mask is null || !TryReadValue(text, value, level, out var from, out var to, out var isQuoted, out var isEnded))
                continue;
            reading.HasNoEnd |= !isEnded;
            masked ??= new System.Text.StringBuilder(text.Length);
            masked.Append(text, kept, from - kept);
            if (!isQuoted)
                masked.Append('\\', level).Append('"');
            masked.Append(mask);
            if (!isQuoted)
                masked.Append('\\', level).Append('"');
            kept = to;
            at = to - 1;
        }

        return masked is null ? text : masked.Append(text, kept, text.Length - kept).ToString();
    }

    private static int BackslashesBefore(string text, int at)
    {
        var count = 0;
        while (count < LongestLabel && at - count > 0 && text[at - count - 1] == '\\')
            count++;
        return count;
    }

    private static bool TryReadName(string text, int at, int level, Span<char> letters, out int length, out int value)
    {
        length = 0;
        value = at;
        while (at < text.Length && length <= LongestLabel)
        {
            var slashes = 0;
            while (at + slashes < text.Length && slashes <= LongestLabel && text[at + slashes] == '\\')
                slashes++;
            var next = at + slashes;
            if (next >= text.Length)
                return false;
            if (text[next] == '"')
            {
                if (slashes != level || length == 0)
                    return false;
                value = AfterSpace(text, next + 1);
                if (value >= text.Length || text[value] != ':')
                    return false;
                value = AfterSpace(text, value + 1);
                return true;
            }

            if (slashes > 0 && text[next] == 'u' && next + 4 < text.Length && ushort.TryParse(text.AsSpan(next + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
            {
                letters[length++] = (char)code;
                at = next + 5;
            }
            else if (slashes == 0 && (char.IsLetterOrDigit(text[next]) || text[next] is '_' or '-' or ' ' or '.'))
            {
                letters[length++] = text[next];
                at = next + 1;
            }
            else
            {
                return false;
            }
        }

        return false;
    }

    // Written inside a string, a line's end is a backslash and a letter.
    private static int AfterSpace(string text, int at)
    {
        while (at < text.Length)
        {
            var next = at;
            while (next < text.Length && next - at < LongestLabel && text[next] == '\\')
                next++;
            if (next > at && next < text.Length && text[next] is 'n' or 'r' or 't')
                at = next + 1;
            else if (char.IsWhiteSpace(text[at]))
                at++;
            else
                break;
        }

        return at;
    }

    // from and to: what the mask takes the place of. A quoted one keeps its quotes. isEnded: false for a list or an object with no end, so more than the value may be masked.
    private static bool TryReadValue(string text, int at, int level, out int from, out int to, out bool isQuoted, out bool isEnded)
    {
        (from, to, isQuoted, isEnded) = (at, at, false, true);
        var opening = at;
        while (opening < text.Length && opening - at < LongestLabel && text[opening] == '\\')
            opening++;
        if (opening < text.Length && text[opening] == '"')
        {
            isQuoted = true;
            from = opening + 1;
            to = EndOfString(text, from, opening - at, out _);
            return to > from;
        }

        if (at < text.Length && text[at] is '{' or '[')
        {
            (to, isEnded) = EndOfNested(text, at, level);
            return true;
        }

        while (to < text.Length && (char.IsAsciiDigit(text[to]) || text[to] is '-' or '.' or '+' or 'e' or 'E') && (to > from || text[to] == '-' || char.IsAsciiDigit(text[to])))
            to++;
        return to > from;
    }

    // Where the text of a string ends: before its closing quote with the backslashes that belong to it, before the quote that ends the string all of this is in, at the end of the line, or at the end.
    private static int EndOfString(string text, int at, int level, out int after)
    {
        var slashes = 0;
        for (; at < text.Length && text[at] is not ('\n' or '\r'); at++)
        {
            if (text[at] == '\\')
            {
                slashes++;
                continue;
            }

            if (text[at] == '"' && (slashes < level || (slashes - level) % (2 * (level + 1)) == 0))
            {
                after = slashes < level ? at - slashes : at + 1;
                return at - Math.Min(slashes, level);
            }

            slashes = 0;
        }

        after = at;
        return at;
    }

    private static (int At, bool IsEnded) EndOfNested(string text, int at, int level)
    {
        var depth = 0;
        while (at < text.Length)
        {
            if (text[at] is '{' or '[')
                depth++;
            else if (text[at] is '}' or ']' && --depth == 0)
                return (at + 1, true);
            else if (text[at] == '"')
            {
                // Fewer backslashes than its own strings have: the string that all of this is in ends here.
                var slashes = BackslashesBefore(text, at);
                if (slashes < level)
                    return (at - slashes, false);
                _ = EndOfString(text, at + 1, level, out var after);
                at = Math.Max(after, at + 1);
                continue;
            }

            at++;
        }

        return (text.Length, false);
    }

    // A path, or a query string as it was sent: the words and the numbers in one are written with percent signs and pluses.
    public static string MaskAddress(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var masked = MaskText(address, tryCheckDigits: true, new Reading());
        if (!masked.Contains('%', StringComparison.Ordinal) && !masked.Contains('+', StringComparison.Ordinal))
            return masked;

        return string.Join('&', masked.Split('&').Select(part =>
        {
            var plain = Uri.UnescapeDataString(part.Replace('+', ' '));
            var plainMasked = MaskText(plain, tryCheckDigits: true, new Reading());
            return plainMasked == plain ? part : plainMasked;
        }));
    }

    // By the words beside it, whatever its form or country. With none, by an Australian tax file number's check digit, unless a word beside it says that it is another number: one in eleven would pass.
    public static string MaskTaxNumbers(string text, bool tryCheckDigits = true)
    {
        ArgumentNullException.ThrowIfNull(text);
        var plain = Plain(text);
        var masked = MaskPlainTaxNumbers(plain, tryCheckDigits);
        return masked == plain ? text : masked;
    }

    private static string MaskPlainTaxNumbers(string text, bool tryCheckDigits)
    {
        // Nothing before the number is a digit.
        var masked = Written(text, NamedTaxNumberRegex(), static (_, found) => (found.IndexOfAnyInRange('0', '9'), TaxNumberMask));
        return Written(masked, NineDigitsRegex(), tryCheckDigits ? static (around, found) => TaxNumberIn(around, found, tryCheckDigits: true) : static (around, found) => TaxNumberIn(around, found, tryCheckDigits: false));
    }

    // What else the pattern finds it finds to step over: a GUID, a hash or a time has letters, a date has eight digits, an ABN or a BSB with its account eleven or more.
    private static (int From, string With)? TaxNumberIn(Around around, ReadOnlySpan<char> found, bool tryCheckDigits)
    {
        var digits = 0;
        foreach (var letter in found)
        {
            if (char.IsAsciiLetter(letter) || letter == ':')
                return null;
            digits += char.IsAsciiDigit(letter) ? 1 : 0;
        }

        if (digits != 9)
            return null;
        var after = WindowAfter(around.Text, around.At + found.Length);
        if (TaxWordAfter.IsMatch(after))
            return (0, TaxNumberMask);
        return tryCheckDigits && IsTaxFileNumber(found) && !OtherNumberAfter.IsMatch(after) && !OtherNumberBefore.IsMatch(WindowBefore(around.Text, around.At)) ? (0, TaxNumberMask) : null;
    }

    private readonly record struct Around(string Text, int At);

    // From where in what was found the mask stands, to its end; null keeps it.
    private delegate (int From, string With)? MaskOf(Around around, ReadOnlySpan<char> found);

    // Regex.Replace makes four objects of every match, and a body can hold a hundred thousand.
    private static string Written(string text, Regex pattern, MaskOf maskOf)
    {
        System.Text.StringBuilder? written = null;
        var kept = 0;
        foreach (var match in pattern.EnumerateMatches(text))
        {
            if (maskOf(new Around(text, match.Index), text.AsSpan(match.Index, match.Length)) is not { } mask)
                continue;
            if (mask.From == 0 && match.Length == text.Length)
                return mask.With;
            written ??= new System.Text.StringBuilder(text.Length);
            written.Append(text, kept, match.Index + mask.From - kept).Append(mask.With);
            kept = match.Index + match.Length;
        }

        return written is null ? text : written.Append(text, kept, text.Length - kept).ToString();
    }

    // A word cut by the edge of the window is no word.
    private static ReadOnlySpan<char> WindowBefore(string text, int end)
    {
        var start = Math.Max(0, end - Window);
        if (start > 0)
            while (start < end && char.IsAsciiLetter(text[start]))
                start++;
        return text.AsSpan(start, end - start);
    }

    private static ReadOnlySpan<char> WindowAfter(string text, int start)
    {
        var end = Math.Min(text.Length, start + Window);
        if (end < text.Length)
            while (end > start && char.IsAsciiLetter(text[end - 1]))
                end--;
        return text.AsSpan(start, end - start);
    }

    internal static bool IsTaxFileNumber(ReadOnlySpan<char> candidate)
    {
        ReadOnlySpan<int> weights = [1, 4, 3, 7, 5, 8, 6, 9, 10];
        var (count, sum, any) = (0, 0, false);
        foreach (var letter in candidate)
        {
            if (!char.IsAsciiDigit(letter))
                continue;
            if (count == weights.Length)
                return false;
            any |= letter != '0';
            sum += (letter - '0') * weights[count++];
        }

        return count == weights.Length && any && sum % 11 == 0;
    }

    internal static bool IsLuhnValid(ReadOnlySpan<char> candidate)
    {
        var (count, sum, any) = (0, 0, false);
        for (var index = candidate.Length - 1; index >= 0; index--)
        {
            if (!char.IsAsciiDigit(candidate[index]))
                continue;
            var digit = candidate[index] - '0';
            any |= digit != 0;
            if (count++ % 2 == 1)
                digit = digit > 4 ? digit * 2 - 9 : digit * 2;
            sum += digit;
        }

        return count is >= 13 and <= 19 && any && sum % 10 == 0;
    }

    // name=value, as a form or a query writes it.
    private static readonly Regex SecretPair = new(@"(?<lead>(?:^|[?&\s])(?<name>[A-Za-z0-9_\-]{1,64})=)[^&\s]*", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    // Contiguous digits, or groups of four split by single spaces or dashes; a digit-only GUID is never matched.
    [GeneratedRegex(@"(?<![\d-])(?:\d{13,19}|\d{4}(?:[ -]\d{4}){2}[ -]\d{1,7}|\d{4}[ -]\d{6}[ -]\d{5})(?![\d-])", RegexOptions.CultureInvariant)]
    private static partial Regex CardNumberRegex();

    private const string TaxWord = @"(?:TFNs?|TINs?|SSN|ITIN|NINO|UTR|tax[\s_-]?(?:file|payer|reference|identification|identity)?[\s_-]?(?:reference|identification)?[\s_-]?(?:numbers?|no|id|ref|reference)|social\s{1,3}security\s{1,3}(?:number|no)|national\s{1,3}insurance\s{1,3}(?:number|no))";
    private const string TaxWords = TaxWord + "(?![A-Za-z])";
    private const string EndOfWord = "(?:[^A-Za-z]|$)";
    private const RegexOptions Linear = RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // Any dash there is, a slash, a comma, a dot or a few spaces.
    private const string Between = @"[\s\u00A0]{0,3}[/,.\-\u2010-\u2015\u2212]?[\s\u00A0]{0,3}";

    // Up to twenty characters may stand between the words and the number, but never a dollar sign or an ABN's or an ACN's own name; a date, a GUID or a sum after them is not the number.
    [GeneratedRegex(@"(?<lead>(?<![A-Za-z])" + TaxWords + @"(?:(?!ABN|ACN)[^0-9$\r\n]){0,20})(?![0-9]{4}-[0-9]{2}-[0-9]{2}|[0-9a-f]{8}-[0-9a-f]{4}-)(?:[0-9]{3}" + Between + "[0-9]{3}" + Between + @"[0-9]{3}|[0-9](?:[ \u00A0\-]?[0-9]){7,12})(?![0-9]|\.[0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamedTaxNumberRegex();

    // "123 456 782 is her TFN", "123456782 (tax file number)".
    private static readonly Regex TaxWordAfter = new(@"^[\s(,:\-]{0,3}(?:(?:is|was|as|for)\s+)?(?:(?:his|her|their|my|your|our|the|a)\s+)?" + TaxWord + EndOfWord, Linear);

    // "TFN", "Customer's TFN", "her tax file number"; not "no TFN".
    private static readonly Regex TaxWordAlone = new(@"^\s*(?:[A-Za-z'’]+\s+){0,3}" + TaxWord + @"\s*:?\s*$", Linear);
    private static readonly Regex Denied = new(@"^\s*(?:[A-Za-z'’]+\s+){0,2}(?:no|not|without)\s", Linear);

    [GeneratedRegex(@"^\s*[0-9]{2,3}(?:" + Between + @"[0-9]{3}){2}\s*$|^\s*[0-9]{8,13}\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberAloneRegex();

    private const string OtherNumberWords = @"(?:accounts?|acct|a/c|acc|BSB|receipts?|rcpt|ref(?:erence)?s?|invoices?|inv|orders?|payments?|paid|pay|transfers?|tfr|trf|deposits?|withdrawals?|transactions?|txn|direct\s+(?:debit|credit)|BPAY|billers?|CRN|PayIDs?|journals?|batch|cheques?|phone|telephone|tel|mobile|mob|fax|ABN|ACN|policy|claim|case|complaint|licen[cs]e|passport|serial|tracking|parcel|ticket|booking|loan|agreement|contract|quote)";

    private const string Joining = @"[\s.,:;#=/\-(]+";
    private const string JoiningWord = "(?:nos?|num|numbers?|id|is|was|to|from|into|via|ending)";

    // Right beside the number, with only what joins a name to its number between: "account no. ", "Transfer to ", "Account: 062000 ". "The account holder gave" is not beside it. Or as the name of a value in a query string: accountNumber=.
    private static readonly Regex OtherNumberBefore = new("(?:^|[^A-Za-z])" + OtherNumberWords + "(?:(?:" + Joining + "(?:" + JoiningWord + Joining + ")*" + JoiningWord + @"?)?(?:[0-9]{3}-?[0-9]{3}[ ,/]+)?|[A-Za-z_]{0,20}""?[=:][\s""]{0,2})$", Linear);

    private static readonly Regex OtherNumberAfter = new(@"^[\s(,:\-]{1,3}(?:(?:is|was|as)\s+)?(?:(?:his|her|their|my|your|our|the|a|an)\s+)?" + OtherNumberWords + EndOfWord, Linear);

    // A GUID, a hash, a date, an ABN and a BSB with its account number are stepped over whole, so nine digits inside one are never tried. Commas are left to a tax word: a sum has them.
    [GeneratedRegex(@"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}|(?<![0-9A-Za-z])[0-9a-fA-F]{32,}(?![0-9A-Za-z])|(?<![0-9])[0-9]{4}-[0-9]{2}-[0-9]{2}(?:T[0-9:.]+)?|(?<![0-9])[0-9]{2}[ ]?[0-9]{3}[ ]?[0-9]{3}[ ]?[0-9]{3}(?![0-9])|(?<![0-9])[0-9]{3}-[0-9]{3}[ ,/]+[0-9]{5,9}(?![0-9])|(?<![0-9.$])(?<digits>[0-9](?:[ \u00A0\-]?[0-9]){8}|[0-9]{3}(?:[\s\u00A0]{0,3}[/.\u2010-\u2015\u2212\-][\s\u00A0]{0,3}|[ \u00A0]{2,3})[0-9]{3}(?:[\s\u00A0]{0,3}[/.\u2010-\u2015\u2212\-][\s\u00A0]{0,3}|[ \u00A0]{2,3})[0-9]{3})(?![0-9]|[.,][0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex NineDigitsRegex();
}
