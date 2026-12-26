using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StarterApp.ServiceDefaults.Payloads;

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

    private const int DeepestRead = 64;

    // A string inside a body may be JSON itself. One that only looks it costs an exception to find out, and a body can hold a quarter of a million.
    private const int MostFalseStarts = 100;

    public static string MaskPayload(string payload) => TryMaskPayload(payload, out var masked) ? masked : LeftOut;

    // False for a body that cannot be read, so cannot be masked: the caller keeps it out whole and says so. It never throws, since a request waits on it.
    public static bool TryMaskPayload(string payload, out string masked)
    {
        masked = payload;
        if (string.IsNullOrEmpty(payload))
            return true;

        try
        {
            var falseStarts = 0;
            if (!TryMaskJson(payload, ref falseStarts, out masked))
                masked = MaskText(payload);
            if (masked == payload)
                masked = payload;
            return true;
        }
        // A lone surrogate, a name given twice, a list or an object under a secret's name in what is not whole JSON.
        catch (Exception unreadable) when (unreadable is not OutOfMemoryException)
        {
            masked = LeftOut;
            return false;
        }
    }

    // An unchanged body is returned as it came, so the archive keeps its bytes and hash.
    private static bool TryMaskJson(string text, ref int falseStarts, out string masked)
    {
        masked = text;
        var trimmed = text.AsSpan().Trim();
        if (!(trimmed.StartsWith("{") || trimmed.StartsWith("[")))
            return false;

        if (MayBeWholeJson(trimmed))
        {
            JsonNode? node = null;
            try
            {
                node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = DeepestRead });
            }
            catch (JsonException)
            {
                if (++falseStarts > MostFalseStarts || IsDeeperThan(trimmed, DeepestRead))
                    throw new InvalidOperationException("The body cannot be read.");
            }

            if (node is not null)
            {
                if (MaskNode(node, string.Empty, ref falseStarts))
                    masked = node.ToJsonString(WriteOptions);
                return true;
            }
        }

        // Cut short, or no JSON: read as text, where a name's string or number is found and a list or an object under it is not.
        foreach (Match opened in OpenedUnderAName.Matches(text))
            if (IsSecretName(opened.Groups["name"].Value) || IsTaxNumberName(opened.Groups["name"].Value))
                throw new InvalidOperationException("The body cannot be read.");
        return false;
    }

    private static bool MayBeWholeJson(ReadOnlySpan<char> trimmed)
    {
        var inside = trimmed[1..].TrimStart();
        return trimmed[0] == '{'
            ? trimmed[^1] == '}' && inside.Length > 0 && inside[0] is '"' or '}'
            : trimmed[^1] == ']' && inside.Length > 0 && (inside[0] is '"' or '{' or '[' or ']' or 't' or 'f' or 'n' or '-' || char.IsAsciiDigit(inside[0]));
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
        TryMaskJson(text, ref falseStarts, out var masked) ? masked : MaskText(text, tryCheckDigits);

    // Digits and letters of a full-width keyboard, and any script's digits, are read as the plain ones they stand for. A text with none is handed on as it is.
    private static string Plain(string text) =>
        text.Any(c => c is >= '\uFF01' and <= '\uFF5E' || (c > '\u007F' && char.IsDigit(c)))
            ? string.Create(text.Length, text, static (plain, source) =>
            {
                for (var index = 0; index < source.Length; index++)
                    plain[index] = source[index] is >= '\uFF01' and <= '\uFF5E' ? (char)(source[index] - 0xFEE0)
                        : source[index] > '\u007F' && char.IsDigit(source[index]) ? (char)('0' + (int)char.GetNumericValue(source[index]))
                        : source[index];
            })
            : text;

    private static string MaskText(string text, bool tryCheckDigits = true)
    {
        var plain = Plain(text);
        var masked = MaskPlainText(plain, tryCheckDigits);
        return masked == plain ? text : masked;
    }

    private static string MaskPlainText(string text, bool tryCheckDigits)
    {
        var masked = SecretPair.Replace(text, match =>
            IsSecretName(match.Groups["name"].Value) ? match.Groups["lead"].Value + Mask + match.Groups["trail"].Value
            : IsTaxNumberName(match.Groups["name"].Value) && match.Length > match.Groups["lead"].Length + match.Groups["trail"].Length ? match.Groups["lead"].Value + TaxNumberMask + match.Groups["trail"].Value
            : match.Value);
        masked = CardNumberRegex().Replace(masked, match => IsLuhnValid(match.Value) ? Mask : match.Value);
        return MaskPlainTaxNumbers(masked, tryCheckDigits);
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
    private static readonly Regex OpenedUnderAName = new(@"""(?<name>[A-Za-z0-9_\-]{1,64})""\s*:\s*[\[{]", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
    private static readonly Regex SecretPair = new("""(?<lead>"(?<name>[A-Za-z0-9_\-]{1,64})"\s*:\s*")(?:[^"\\]|\\.)*(?<trail>")|(?<lead>"(?<name>[A-Za-z0-9_\-]{1,64})"\s*:\s*)[0-9]+(?<trail>)|(?<lead>(?:^|[?&\s])(?<name>[A-Za-z0-9_\-]{1,64})=)[^&\s]*(?<trail>)""", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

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
