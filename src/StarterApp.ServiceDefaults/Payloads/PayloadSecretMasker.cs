using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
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

    // The name of a tax number held whole; "tfnWithheld" and "taxIdentifierEnding" are not one.
    public static bool IsTaxNumberName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length < ShortestName)
            return false;
        var normalized = Normalize(name);
        // What says that it is masked already, and the id of a business for the tax on sales, which is printed on its invoices.
        if (normalized.StartsWith("masked", StringComparison.Ordinal) || normalized.EndsWith("masked", StringComparison.Ordinal) || normalized.EndsWith("salestaxid", StringComparison.Ordinal))
            return false;
        return TaxNumberNames.Contains(normalized)
            || TaxNumberNameParts.Any(part => normalized.EndsWith(part, StringComparison.Ordinal) || normalized.EndsWith(part + "field", StringComparison.Ordinal))
            || TaxNumberNameEndings.Any(ending => normalized.EndsWith(ending, StringComparison.Ordinal));
    }

    public static bool IsSecretName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length < ShortestName)
            return false;
        var normalized = Normalize(name);
        return SecretNames.Contains(normalized) || SecretNameParts.Any(part => normalized.Contains(part, StringComparison.Ordinal));
    }

    public const string LeftOut = "[left out: it could not be read to mask what is private in it]";
    public const string RestLeftOut = "[the value it was cut in is left out: half of one cannot be read to mask what is private in it]";

    private const int DeepestRead = 64;

    // A string inside a body may be JSON itself. One that only looks it costs an exception to find out, and a body can hold a quarter of a million; after these the rest are read as the text they most likely are.
    private const int MostFalseStarts = 100;

    public static string MaskPayload(string payload) => TryMaskPayload(payload, out var masked) ? masked : LeftOut;

    public static bool TryMaskPayload(string payload, out string masked) => TryMaskPayload(payload, out masked, out _);

    // False for a body that cannot be read, so cannot be masked: the caller keeps it out whole and says so. isCut: the capture stopped at its size limit, so the value it was in is half a value and is dropped. Nothing else is ever shortened: a note that begins like JSON is a note.
    // leftOut says what is missing, and is null when nothing is. It never throws, since a request waits on it.
    public static bool TryMaskPayload(string payload, out string masked, out string? leftOut, bool isCut = false)
    {
        masked = payload;
        leftOut = null;
        if (string.IsNullOrEmpty(payload))
            return true;

        try
        {
            masked = MaskWhole(payload, isCut, out var isShortened);
            if (masked == payload)
                masked = payload;
            leftOut = isShortened ? RestLeftOut : null;
            return true;
        }
        // A lone surrogate, or a name given twice.
        catch (Exception unreadable) when (unreadable is not OutOfMemoryException)
        {
            masked = leftOut = LeftOut;
            return false;
        }
    }

    private static string MaskWhole(string text, bool isCut, out bool isShortened)
    {
        isShortened = false;
        if (text[0] == '\uFEFF')
            return text[0] + (text.Length == 1 ? string.Empty : MaskWhole(text[1..], isCut, out isShortened));

        var falseStarts = 0;
        if (TryMaskJson(text, ref falseStarts, out var masked))
            return masked;

        var trimmed = text.AsSpan().Trim();
        if (MayBeJson(trimmed) && IsDeeperThan(trimmed, DeepestRead))
            throw new InvalidOperationException("The body cannot be read.");
        if (trimmed.Length > 1 && trimmed[0] == '"' && trimmed[^1] == '"' && Parsed(text) is JsonValue root && root.TryGetValue<string>(out var said))
            return MaskString(said, ref falseStarts, tryCheckDigits: true) is var hidden && hidden == said ? text : JsonSerializer.Serialize(hidden, WriteOptions);
        if (!isCut)
            return MaskText(text);

        if (MayBeJson(trimmed) && WholePart(text, out var open) is { } whole)
        {
            isShortened = true;
            var node = JsonNode.Parse(whole)!;
            masked = MaskNode(node, string.Empty, ref falseStarts) ? node.ToJsonString(WriteOptions) : whole;
            // Left open where it was cut, so nobody takes it for the whole. A list that was cut may have become a mask, which has no end to take off.
            while (open-- > 0 && masked[^1] is '}' or ']')
                masked = masked[..^1];
            return masked;
        }

        // Half a number has no check digit and may be too short to be known for one.
        var end = text.Length;
        while (end > 0 && text.Length - end < LongestLabel && (char.IsDigit(text[end - 1]) || text[end - 1] is ' ' or '\u00A0' or '-' or '.' or '/'))
            end--;
        isShortened = end < text.Length;
        return MaskText(text[..end]);
    }

    // An unchanged body is returned as it came, so the archive keeps its bytes and hash.
    private static bool TryMaskJson(string text, ref int falseStarts, out string masked)
    {
        masked = text;
        var trimmed = text.AsSpan().Trim();
        if (!MayBeJson(trimmed) || trimmed[^1] != (trimmed[0] == '{' ? '}' : ']') || falseStarts >= MostFalseStarts)
            return false;

        if (Parsed(text) is not { } node)
        {
            falseStarts++;
            return false;
        }

        if (MaskNode(node, string.Empty, ref falseStarts))
            masked = node.ToJsonString(WriteOptions);
        return true;
    }

    private static JsonNode? Parsed(string text)
    {
        try
        {
            return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = DeepestRead });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // What a JSON reader has read when the text ends, with what is open closed: the value it was in is not there. Null when the text goes wrong before it ends, so was no JSON that was cut.
    private static string? WholePart(string text, out int open)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        var reader = new Utf8JsonReader(bytes, isFinalBlock: false, new JsonReaderState(new JsonReaderOptions { MaxDepth = DeepestRead }));
        var closing = new Stack<char>();
        long whole = 0;
        open = 0;
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                    closing.Push(reader.TokenType == JsonTokenType.StartObject ? '}' : ']');
                else if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
                    closing.Pop();
                if (reader.TokenType != JsonTokenType.PropertyName)
                    whole = reader.BytesConsumed;
            }
        }
        catch (JsonException)
        {
            return null;
        }

        open = closing.Count;
        return System.Text.Encoding.UTF8.GetString(bytes, 0, (int)whole) + string.Concat(closing);
    }

    private static bool MayBeJson(ReadOnlySpan<char> trimmed)
    {
        if (trimmed.Length == 0 || trimmed[0] is not ('{' or '['))
            return false;
        var inside = trimmed[1..].TrimStart();
        return inside.Length == 0 || (trimmed[0] == '{'
            ? inside[0] is '"' or '}'
            : inside[0] is '"' or '{' or '[' or ']' or '-' || char.IsAsciiDigit(inside[0]) || inside.StartsWith("true") || inside.StartsWith("false") || inside.StartsWith("null"));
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

    // name: of the field a list is in, which says what its numbers are.
    private static bool MaskNode(JsonNode node, string name, ref int falseStarts)
    {
        var changed = false;
        if (node is JsonObject jsonObject)
        {
            // {"kind":"TFN","reference":"123456782"}: the word is beside the number, in a field of its own.
            var isAboutATaxNumber = jsonObject.Any(property => IsATaxWord(property.Value));
            foreach (var property in jsonObject.ToList())
            {
                if (IsSecretName(property.Key))
                {
                    jsonObject[property.Key] = Mask;
                    changed = true;
                }
                else if (IsTaxNumberName(property.Key) && MayHoldANumber(property.Value))
                {
                    jsonObject[property.Key] = TaxNumberMask;
                    changed = true;
                }
                else if (property.Value is JsonValue value && value.TryGetValue<string>(out var text))
                {
                    var masked = isAboutATaxNumber && text.Length <= LongestLabel && NumberAloneRegex().IsMatch(text) ? TaxNumberMask : MaskString(text, ref falseStarts, tryCheckDigits: !IsAnotherNumber(property.Key));
                    if (masked != text)
                    {
                        jsonObject[property.Key] = masked;
                        changed = true;
                    }
                }
                else if (property.Value is JsonValue number && IsABareTaxNumber(number.ToJsonString(), property.Key, isAboutATaxNumber))
                {
                    jsonObject[property.Key] = TaxNumberMask;
                    changed = true;
                }
                else if (property.Value is not null)
                {
                    changed |= MaskNode(property.Value, property.Key, ref falseStarts);
                }
            }
        }
        else if (node is JsonArray jsonArray)
        {
            var isAboutATaxNumber = jsonArray.Any(IsATaxWord);
            for (var index = 0; index < jsonArray.Count; index++)
            {
                if (jsonArray[index] is JsonValue value && value.TryGetValue<string>(out var text))
                {
                    var masked = isAboutATaxNumber && text.Length <= LongestLabel && NumberAloneRegex().IsMatch(text) ? TaxNumberMask : MaskString(text, ref falseStarts, tryCheckDigits: !IsAnotherNumber(name));
                    if (masked != text)
                    {
                        jsonArray[index] = masked;
                        changed = true;
                    }
                }
                else if (jsonArray[index] is JsonValue number && IsABareTaxNumber(number.ToJsonString(), name, isAboutATaxNumber))
                {
                    jsonArray[index] = TaxNumberMask;
                    changed = true;
                }
                else if (jsonArray[index] is { } item)
                {
                    changed |= MaskNode(item, name, ref falseStarts);
                }
            }
        }
        return changed;
    }

    // Null, empty, true and false say whether a number was given, and are kept.
    private static bool MayHoldANumber(JsonNode? value) => value switch
    {
        null => false,
        JsonValue single => single.TryGetValue<string>(out var text) ? text.Length > 0 && text != TaxNumberMask : !single.TryGetValue<bool>(out _),
        _ => true,
    };

    private static bool IsATaxWord(JsonNode? value) => value is JsonValue word && word.TryGetValue<string>(out var said) && said.Length <= LongestLabel && TaxWordAlone.IsMatch(said) && !Denied.IsMatch(said);

    // A number that stands alone under a name, as in a log's property.
    public static bool IsATaxNumber(string name, string number)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(number);
        return IsTaxNumberName(name) || IsABareTaxNumber(number, name, isAboutATaxNumber: false);
    }

    private static bool IsABareTaxNumber(string number, string name, bool isAboutATaxNumber)
    {
        if (number.Length is < 8 or > 9 || !number.All(char.IsAsciiDigit))
            return false;
        var normalized = Normalize(name);
        return isAboutATaxNumber || (IsTaxFileNumber(number) && !IsAnotherNumber(name) && !CountNameParts.Any(part => normalized.EndsWith(part, StringComparison.Ordinal)));
    }

    private static bool IsAnotherNumber(string name)
    {
        var normalized = Normalize(name);
        return OtherNumberNameParts.Any(part => normalized.Contains(part, StringComparison.Ordinal));
    }

    private static string MaskString(string text, ref int falseStarts, bool tryCheckDigits) =>
        TryMaskInnerJson(text, ref falseStarts, out var masked) ? masked : MaskText(text, tryCheckDigits);

    // JSON in a string that cannot be read is text like any other, and no reason to lose the body it is in.
    private static bool TryMaskInnerJson(string text, ref int falseStarts, out string masked)
    {
        try
        {
            return TryMaskJson(text, ref falseStarts, out masked);
        }
        catch (Exception unreadable) when (unreadable is ArgumentException or InvalidOperationException)
        {
            falseStarts++;
            masked = text;
            return false;
        }
    }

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

    private static string MaskText(string text, bool tryCheckDigits = true)
    {
        var plain = Plain(text);
        var masked = MaskPlainText(plain, tryCheckDigits);
        return masked == plain ? text : masked;
    }

    private static string MaskPlainText(string text, bool tryCheckDigits)
    {
        var masked = SecretPair.Replace(MaskQuotedPairs(text), match =>
            IsSecretName(match.Groups["name"].Value) ? match.Groups["lead"].Value + Mask
            : IsTaxNumberName(match.Groups["name"].Value) && match.Length > match.Groups["lead"].Length ? match.Groups["lead"].Value + TaxNumberMask
            : match.Value);
        masked = CardNumberRegex().Replace(masked, match => IsLuhnValid(match.Value) ? Mask : match.Value);
        return MaskPlainTaxNumbers(masked, tryCheckDigits);
    }

    // "name": value wherever it stands in a text: in JSON that is cut or goes wrong, after "data:", or inside a string of it, where each quote has a backslash or more before it. The value may be a string, a number, a list or an object; one with no end goes to the end of the text, and a string to the end of its line.
    // It reads the text once: a name is at most 64 letters, and after a value it goes on behind it.
    private static string MaskQuotedPairs(string text)
    {
        System.Text.StringBuilder? masked = null;
        var kept = 0;
        for (var at = text.IndexOf('"', StringComparison.Ordinal); at >= 0; at = at + 1 < text.Length ? text.IndexOf('"', at + 1) : -1)
        {
            var level = BackslashesBefore(text, at);
            if (!TryReadName(text, at + 1, level, out var name, out var value))
                continue;
            var mask = IsSecretName(name) ? Mask : IsTaxNumberName(name) ? TaxNumberMask : null;
            if (mask is null || !TryReadValue(text, value, level, out var from, out var to, out var isQuoted))
                continue;
            masked ??= new System.Text.StringBuilder(text.Length);
            var quote = isQuoted ? string.Empty : string.Concat(new string('\\', level), "\"");
            masked.Append(text, kept, from - kept).Append(quote).Append(mask).Append(quote);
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

    private static bool TryReadName(string text, int at, int level, out string name, out int value)
    {
        var letters = new System.Text.StringBuilder();
        name = string.Empty;
        value = at;
        while (at < text.Length && letters.Length <= LongestLabel)
        {
            var slashes = 0;
            while (at + slashes < text.Length && slashes <= LongestLabel && text[at + slashes] == '\\')
                slashes++;
            var next = at + slashes;
            if (next >= text.Length)
                return false;
            if (text[next] == '"')
            {
                if (slashes != level || letters.Length == 0)
                    return false;
                name = letters.ToString();
                value = AfterSpace(text, next + 1);
                if (value >= text.Length || text[value] != ':')
                    return false;
                value = AfterSpace(text, value + 1);
                return true;
            }

            if (slashes > 0 && text[next] == 'u' && next + 4 < text.Length && ushort.TryParse(text.AsSpan(next + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
            {
                letters.Append((char)code);
                at = next + 5;
            }
            else if (slashes == 0 && (char.IsLetterOrDigit(text[next]) || text[next] is '_' or '-' or ' ' or '.'))
            {
                letters.Append(text[next]);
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

    // from and to: what the mask takes the place of. A quoted one keeps its quotes.
    private static bool TryReadValue(string text, int at, int level, out int from, out int to, out bool isQuoted)
    {
        (from, to, isQuoted) = (at, at, false);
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
            to = EndOfNested(text, at, level);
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

    private static int EndOfNested(string text, int at, int level)
    {
        var depth = 0;
        while (at < text.Length)
        {
            if (text[at] is '{' or '[')
                depth++;
            else if (text[at] is '}' or ']' && --depth == 0)
                return at + 1;
            else if (text[at] == '"')
            {
                // Fewer backslashes than its own strings have: the string that all of this is in ends here.
                var slashes = BackslashesBefore(text, at);
                if (slashes < level)
                    return at - slashes;
                _ = EndOfString(text, at + 1, level, out var after);
                at = Math.Max(after, at + 1);
                continue;
            }

            at++;
        }

        return text.Length;
    }

    // A path, or a query string as it was sent: the words and the numbers in one are written with percent signs and pluses.
    public static string MaskAddress(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var masked = MaskText(address);
        if (!masked.Contains('%', StringComparison.Ordinal) && !masked.Contains('+', StringComparison.Ordinal))
            return masked;

        return string.Join('&', masked.Split('&').Select(part =>
        {
            var plain = Uri.UnescapeDataString(part.Replace('+', ' '));
            var plainMasked = MaskText(plain);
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
        var masked = NamedTaxNumberRegex().Replace(text, match => match.Groups["lead"].Value + TaxNumberMask);
        return NineDigitsRegex().Replace(masked, match =>
        {
            if (!match.Groups["digits"].Success)
                return match.Value;
            var isValid = tryCheckDigits && IsTaxFileNumber(match.Value);
            var after = WindowAfter(masked, match.Index + match.Length);
            if (TaxWordAfter.IsMatch(after))
                return TaxNumberMask;
            return isValid && !OtherNumberAfter.IsMatch(after) && !OtherNumberBefore.IsMatch(WindowBefore(masked, match.Index)) ? TaxNumberMask : match.Value;
        });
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

    internal static bool IsTaxFileNumber(string candidate)
    {
        int[] weights = [1, 4, 3, 7, 5, 8, 6, 9, 10];
        var digits = candidate.Where(char.IsAsciiDigit).Select(digit => digit - '0').ToArray();
        return digits.Length == weights.Length && digits.Any(digit => digit != 0) && digits.Zip(weights, (digit, weight) => digit * weight).Sum() % 11 == 0;
    }

    internal static bool IsLuhnValid(string candidate)
    {
        var digits = candidate.Where(char.IsAsciiDigit).Select(digit => digit - '0').ToArray();
        if (digits.Length is < 13 or > 19 || digits.All(digit => digit == 0))
            return false;

        var sum = 0;
        for (var index = 0; index < digits.Length; index++)
        {
            var digit = digits[digits.Length - 1 - index];
            if (index % 2 == 1)
            {
                digit *= 2;
                if (digit > 9)
                    digit -= 9;
            }
            sum += digit;
        }
        return sum % 10 == 0;
    }

    private static string Normalize(string name) =>
        new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    // A "name": "value" pair in JSON that did not parse (a truncated body), or name=value in a form or query string.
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
