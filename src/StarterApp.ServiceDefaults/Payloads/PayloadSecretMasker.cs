using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StarterApp.ServiceDefaults.Payloads;

// Runs on every text payload before it is archived, audited or logged. The archive's full-body rule stops short of secrets, which have no audit value, and of tax numbers, which are recorded only where the law needs them.
public static partial class PayloadSecretMasker
{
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

    // The name of a tax number held whole; "tfnWithheld" and "taxIdentifierEnding" are not one.
    public static bool IsTaxNumberName(string name)
    {
        var normalized = Normalize(name);
        return TaxNumberNames.Contains(normalized)
            || TaxNumberNameParts.Any(part => normalized.EndsWith(part, StringComparison.Ordinal) || normalized.EndsWith(part + "field", StringComparison.Ordinal))
            || TaxNumberNameEndings.Any(ending => normalized.EndsWith(ending, StringComparison.Ordinal));
    }

    public static bool IsSecretName(string name)
    {
        var normalized = Normalize(name);
        return SecretNames.Contains(normalized) || SecretNameParts.Any(part => normalized.Contains(part, StringComparison.Ordinal));
    }

    public static string MaskPayload(string payload)
    {
        if (string.IsNullOrEmpty(payload))
            return payload;

        if (!TryMaskJson(payload, out var masked))
            masked = MaskText(payload);
        return masked == payload ? payload : masked;
    }

    // An unchanged body is returned as it came, so the archive keeps its bytes and hash.
    private static bool TryMaskJson(string text, out string masked)
    {
        masked = text;
        var trimmed = text.TrimStart();
        if (!(trimmed.StartsWith('{') || trimmed.StartsWith('[')))
            return false;

        try
        {
            var node = JsonNode.Parse(text);
            if (node is null)
                return false;
            if (MaskNode(node))
                masked = node.ToJsonString(WriteOptions);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return false;
        }
    }

    private static bool MaskNode(JsonNode node)
    {
        var changed = false;
        if (node is JsonObject jsonObject)
        {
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
                    var masked = MaskString(text, tryCheckDigits: !IsAnotherNumber(property.Key));
                    if (masked != text)
                    {
                        jsonObject[property.Key] = masked;
                        changed = true;
                    }
                }
                else if (property.Value is not null)
                {
                    changed |= MaskNode(property.Value);
                }
            }
        }
        else if (node is JsonArray jsonArray)
        {
            for (var index = 0; index < jsonArray.Count; index++)
            {
                if (jsonArray[index] is JsonValue value && value.TryGetValue<string>(out var text))
                {
                    var masked = MaskString(text);
                    if (masked != text)
                    {
                        jsonArray[index] = masked;
                        changed = true;
                    }
                }
                else if (jsonArray[index] is { } item)
                {
                    changed |= MaskNode(item);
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

    private static bool IsAnotherNumber(string name)
    {
        var normalized = Normalize(name);
        return OtherNumberNameParts.Any(part => normalized.Contains(part, StringComparison.Ordinal));
    }

    private static string MaskString(string text, bool tryCheckDigits = true) =>
        TryMaskJson(text, out var masked) ? masked : MaskText(text, tryCheckDigits);

    private static string MaskText(string text, bool tryCheckDigits = true)
    {
        var masked = SecretPairRegex().Replace(text, match =>
            IsSecretName(match.Groups["name"].Value) ? match.Groups["lead"].Value + Mask + match.Groups["trail"].Value
            : IsTaxNumberName(match.Groups["name"].Value) && match.Length > match.Groups["lead"].Length + match.Groups["trail"].Length ? match.Groups["lead"].Value + TaxNumberMask + match.Groups["trail"].Value
            : match.Value);
        masked = CardNumberRegex().Replace(masked, match => IsLuhnValid(match.Value) ? Mask : match.Value);
        return MaskTaxNumbers(masked, tryCheckDigits);
    }

    // By the words before it, whatever its form or country; then an Australian tax file number by its check digit, with no words at all.
    public static string MaskTaxNumbers(string text, bool tryCheckDigits = true)
    {
        ArgumentNullException.ThrowIfNull(text);
        var masked = NamedTaxNumberRegex().Replace(text, match => match.Groups["lead"].Value + TaxNumberMask);
        return tryCheckDigits
            ? NineDigitsRegex().Replace(masked, match => match.Groups["digits"].Success && IsTaxFileNumber(match.Groups["digits"].Value) ? TaxNumberMask : match.Value)
            : masked;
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
    [GeneratedRegex("""(?<lead>"(?<name>[A-Za-z0-9_\-]{1,64})"\s*:\s*")(?:[^"\\]|\\.)*(?<trail>")|(?<lead>(?<=^|[&?\s])(?<name>[A-Za-z0-9_\-]{1,64})=)[^&\s]*(?<trail>)""", RegexOptions.CultureInvariant)]
    private static partial Regex SecretPairRegex();

    // Contiguous digits, or groups of four split by single spaces or dashes; a digit-only GUID is never matched.
    [GeneratedRegex(@"(?<![\d-])(?:\d{13,19}|\d{4}(?:[ -]\d{4}){2}[ -]\d{1,7}|\d{4}[ -]\d{6}[ -]\d{5})(?![\d-])", RegexOptions.CultureInvariant)]
    private static partial Regex CardNumberRegex();

    // Up to twenty characters may stand between the words and the number, but never an ABN's or an ACN's own name; a date or a GUID after them is not the number.
    [GeneratedRegex(@"(?<lead>(?<![A-Za-z])(?:TFNs?|TINs?|SSN|ITIN|NINO|UTR|tax[\s_-]?(?:file|payer|reference|identification|identity)?[\s_-]?(?:reference|identification)?[\s_-]?(?:numbers?|no|id|ref|reference)|social\s+security\s+(?:number|no)|national\s+insurance\s+(?:number|no))(?![A-Za-z])(?:(?!ABN|ACN)[^0-9\r\n]){0,20})(?![0-9]{4}-[0-9]{2}-[0-9]{2}|[0-9a-f]{8}-[0-9a-f]{4}-)(?:[0-9]{3}\.[0-9]{3}\.[0-9]{3}|[0-9](?:[ \u00A0\-]?[0-9]){7,12})(?![0-9]|\.[0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamedTaxNumberRegex();

    // A GUID, a hash, a date, an ABN and a BSB with its account number are stepped over whole, so nine digits inside one are never tried.
    [GeneratedRegex(@"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}|(?<![0-9A-Za-z])[0-9a-fA-F]{32,}(?![0-9A-Za-z])|(?<![0-9])[0-9]{4}-[0-9]{2}-[0-9]{2}(?:T[0-9:.]+)?|(?<![0-9])[0-9]{2}[ ]?[0-9]{3}[ ]?[0-9]{3}[ ]?[0-9]{3}(?![0-9])|(?<![0-9])[0-9]{3}-[0-9]{3}[ ,/]+[0-9]{5,9}(?![0-9])|(?<![0-9.])(?<digits>[0-9](?:[ \u00A0\-]?[0-9]){8})(?![0-9]|\.[0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex NineDigitsRegex();
}
