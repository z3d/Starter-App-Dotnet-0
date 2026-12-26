using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

public class PayloadSecretMaskerTests
{
    [Theory]
    [InlineData("""{"a":{"b":[{"clientSecret":"S3CRET-VALUE"}]}}""")]
    [InlineData("""{"refresh_token":"S3CRET-VALUE"}""")]
    [InlineData("""{"oneTimeCode":"S3CRET-VALUE"}""")]
    [InlineData("""{"pin":"S3CRET-VALUE"}""")]
    [InlineData("""{"cvv":"S3CRET-VALUE"}""")]
    [InlineData("""{"redacted":true,"alreadyMasked":"yes","password":"S3CRET-VALUE"}""")]
    [InlineData("""{"body":"{\"password\":\"S3CRET-VALUE\"}"}""")]
    [InlineData("""["{\"apiKey\":\"S3CRET-VALUE\"}"]""")]
    [InlineData("""{"password":"S3CRET-VALUE","note":"cut sh""")]
    [InlineData("grant_type=password&password=S3CRET-VALUE&username=ada")]
    public void MaskPayload_MasksSecretsAtAnyDepthAndInEveryShape(string payload)
    {
        var masked = PayloadSecretMasker.MaskPayload(payload);

        Assert.DoesNotContain("S3CRET-VALUE", masked, StringComparison.Ordinal);
        Assert.Contains(PayloadSecretMasker.Mask, masked, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("paid with 4111 1111 1111 1111 today")]
    [InlineData("paid with 4111-1111-1111-1111 today")]
    [InlineData("""{"note":"card 5555555555554444 on file"}""")]
    [InlineData("amex 3782 822463 10005")]
    public void MaskPayload_MasksLuhnValidCardNumbersInText(string payload)
    {
        var masked = PayloadSecretMasker.MaskPayload(payload);

        Assert.Contains(PayloadSecretMasker.Mask, masked, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\d{4}[ -]?\d{4}[ -]?\d{4}", masked);
    }

    [Theory]
    [InlineData("""{"orderId":"00000000-0000-0000-0000-000000000001","shipping":"express","total":42}""")]
    [InlineData("""{ "note" : "reference 4111111111111112 is not a card",   "count": 3 }""")]
    [InlineData("order 1234567890 shipped")]
    public void MaskPayload_LeavesABodyWithNoSecretByteForByte(string payload)
    {
        Assert.Same(payload, PayloadSecretMasker.MaskPayload(payload));
    }

    [Theory]
    [InlineData("""{"taxFileNumber":"123456782"}""")]
    [InlineData("""{"tax_file_number":123456782}""")]
    [InlineData("""{"investor":[{"originalTfn":"123 456 782"}]}""")]
    [InlineData("""{"TIN":"123456782","country":"US"}""")]
    [InlineData("""{"taxReferenceNumber":"0123456782"}""")]
    [InlineData("""{"supplierTaxId":"GB123456782"}""")]
    [InlineData("""{"incomeTaxNumber":"9123456782"}""")]
    [InlineData("""{"tins":["123456782"]}""")]
    [InlineData("""{"taxFileNumber":"123456782","note":"cut sh""")]
    [InlineData("name=Ada&taxFileNumber=123456782")]
    [InlineData("""{"note":"Her TFN is 123 456 782, she says"}""")]
    [InlineData("""{"note":"tax file number: 123-456-782"}""")]
    [InlineData("""{"note":"reads 123456782 off the card"}""")]
    [InlineData("""{"search":"123 456 782"}""")]
    [InlineData("SARS tax reference number 0123456782")]
    [InlineData("<TFN>123456782</TFN>")]
    [InlineData("TFN 123456789, one digit out")]
    [InlineData("Tax File No. 123.456.782")]
    [InlineData("""{"accountNumber":"TFN 123456782"}""")]
    [InlineData("""{"number":123456782}""")]
    [InlineData("""{"kind":"TFN","reference":"123456782"}""")]
    [InlineData("""{"kind":"Tax file number","account":123456782}""")]
    [InlineData("123 456 782 is her TFN")]
    [InlineData("account 123456782 is his tax file number")]
    [InlineData("for his account, TFN 123456782")]
    [InlineData("reads 123456782.")]
    [InlineData("Customer gave 123 456 782")]
    [InlineData("loan for 123 456 782")]
    [InlineData("the account of 123 456 782")]
    [InlineData("the account holder gave 123 456 782")]
    [InlineData("123.456.782")]
    [InlineData("[123456782]")]
    [InlineData("""{"seen":[123456782,"123 456 782"]}""")]
    [InlineData("""["TFN",123456789]""")]
    [InlineData("""{"label":"Customer's TFN","reference":"123456782"}""")]
    [InlineData("gave １２３ ４５６ ７８２")]
    [InlineData("ＴＦＮ：１２３４５６７８２")]
    public void MaskPayload_MasksATaxNumber_ByItsNameItsWordsOrItsCheckDigit(string payload)
    {
        var masked = PayloadSecretMasker.MaskPayload(payload);

        Assert.DoesNotMatch("123[ .-]?456[ .-]?78", masked);
        Assert.Contains(PayloadSecretMasker.TaxNumberMask, masked, StringComparison.Ordinal);
        Assert.Equal(masked, PayloadSecretMasker.MaskPayload(masked));
    }

    // 123456782 passes the tax file number's check digit in each; what says that it is another number leaves it as it is.
    [Theory]
    [InlineData("""{"abn":"51 824 753 556","note":"ABN 51 824 753 556 on the invoice"}""")]
    [InlineData("""{"accountNumber":"123456782","customerReference":"123456782","amount":123456782}""")]
    [InlineData("""{"taxFileNumber":null,"hasTfn":true,"tfnWithheld":123.45,"taxIdentifierEnding":"782","tfnExemption":"Pensioner"}""")]
    [InlineData("""{"id":"12345678-2123-4567-8212-345678212345","on":"2026-12-26","at":"2026-12-26T00:12:34.5678900+11:00"}""")]
    [InlineData("""{"note":"TFN withheld, ABN 51 824 753 556 quoted; pay 062-000 123456782 by 2026-12-26"}""")]
    [InlineData("tax not withheld 12345678 times; tax reference period 2026-12-26; TFN withholding 12345678.90")]
    [InlineData("receipt 123456783 and 1234567820 posted, $123456782.50")]
    [InlineData("account 123456782, receipt no. 123456782, ref: 123456782")]
    [InlineData("Transfer to 123456782 RENT")]
    [InlineData("Account: 062000 123456782")]
    [InlineData("""{"accounts":[123456782,"123456782"]}""")]
    [InlineData("""{"label":"no TFN","accountNumber":"123456782"}""")]
    [InlineData("Ｒｅｆ １２３４５６７８２ paid")]
    [InlineData("10.123.456.782 answered")]
    [InlineData("123456782 (her account)")]
    [InlineData("""{"accountId":123456782,"count":123456782,"total":123456782}""")]
    [InlineData("sums of 123,456,782 and $123456782")]
    public void MaskPayload_LeavesAnotherNumberAlone(string payload)
    {
        Assert.Same(payload, PayloadSecretMasker.MaskPayload(payload));
    }

    [Theory]
    [InlineData("/api/v1/parties/123456782")]
    [InlineData("?search=123+456+782&page=2")]
    [InlineData("?q=TFN%20123%2F456%2F782")]
    public void MaskAddress_MasksATaxNumber_HoweverTheAddressWritesIt(string address) =>
        Assert.Contains(PayloadSecretMasker.TaxNumberMask, PayloadSecretMasker.MaskAddress(address), StringComparison.Ordinal);

    [Theory]
    [InlineData("/api/v1/accounts/123456782")]
    [InlineData("?accountNumber=123456782&page=2")]
    [InlineData("GET /api/v1/parties/01900000-0000-7000-8000-000000000000?from=2026-12-26")]
    public void MaskAddress_LeavesAnotherNumberAlone(string address) => Assert.Equal(address, PayloadSecretMasker.MaskAddress(address));

    [Fact]
    public void LogRedactor_MasksAFieldNobodyListed_EvenWhenItIsNotSensitive()
    {
        var redactor = new JsonPayloadRedactor(Options.Create(new PayloadCaptureOptions()));

        var redacted = redactor.Redact("""{"favouriteColour":"teal","orderId":"o-1"}""", "application/json");

        Assert.DoesNotContain("teal", redacted, StringComparison.Ordinal);
        Assert.Contains("\"orderId\":\"o-1\"", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CaptureAsync_ArchivesTheBodyWithItsSecretsMasked_AndTheRestInFull()
    {
        var store = new InMemoryPayloadArchiveStore();
        var options = Options.Create(new PayloadCaptureOptions());
        var sink = new PayloadCaptureSink(store, new JsonPayloadRedactor(options), TimeProvider.System, options,
            NullLogger<PayloadCaptureSink>.Instance);

        var record = await sink.CaptureAsync(new PayloadCaptureRequest
        {
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = "application/json",
            Payload = """{"name":"Ada","email":"ada@example.com","password":"S3CRET-VALUE"}"""
        }, CancellationToken.None);

        Assert.NotNull(record);
        Assert.Equal("""{"name":"Ada","email":"ada@example.com","password":"***SECRET***"}""", record.Payload);
        Assert.DoesNotContain(store.Lines.Values.SelectMany(lines => lines), line => line.Contains("S3CRET-VALUE", StringComparison.Ordinal));
    }

    // What cannot be read cannot be masked: half a surrogate pair, a name given twice, and one nested deeper than anything here is read.
    [Theory]
    [InlineData("{\"note\":\"\\ud800\",\"password\":\"hunter2\"}")]
    [InlineData("{\"\\ud800\":1,\"password\":\"hunter2\"}")]
    [InlineData("{\"inner\":\"{\\\"note\\\":\\\"\\\\ud800\\\"}\",\"password\":\"hunter2\"}")]
    [InlineData("{\"a\":1,\"a\":2,\"password\":{\"value\":\"hunter2\"}}")]
    public void ABodyThatCannotBeRead_IsLeftOutWhole_AndNeverThrows(string payload)
    {
        Assert.False(PayloadSecretMasker.TryMaskPayload(payload, out var masked));
        Assert.Equal(PayloadSecretMasker.LeftOut, masked);
        Assert.Equal(PayloadSecretMasker.LeftOut, PayloadSecretMasker.MaskPayload(payload));
    }

    // JSON cut at the size limit, or wrong further on, is read as far as a reader gets, and the value it was in is dropped whole.
    [Theory]
    [InlineData("{\"note\":\"kept\",\"password\":\"hunt", "{\"note\":\"kept\"")]
    [InlineData("{\"note\":\"kept\",\"taxFileNumber\":\"QQ 12 34", "{\"note\":\"kept\"")]
    [InlineData("{\"note\":\"kept\",\"taxFileNumber\":12345678", "{\"note\":\"kept\"")]
    [InlineData("{\"pass\\u0077ord\":\"hunter2\",\"note\":\"cut sho", "{\"password\":\"***SECRET***\"")]
    [InlineData("{\"password\":{\"value\":\"hunter2\"},\"rest\":\"cut sho", "{\"password\":\"***SECRET***\"")]
    [InlineData("{\"list\":[{\"password\":\"hunter2\",\"a\":1},{\"password\":\"hun", "{\"list\":[{\"password\":\"***SECRET***\",\"a\":1},{")]
    [InlineData("{\"tfns\":[\"078-05-1120\",\"078-05", "{\"tfns\":\"***TAXNUM***\"")]
    [InlineData("{\"inner\":\"{\\\"note\\\":1,\\\"password\\\":\\\"hunt\",\"note\":\"kept\"}", "{\"inner\":\"{\\\"note\\\":1\",\"note\":\"kept\"}")]
    [InlineData("{\"note\":\"kept\" \"password\":\"hunter2\"}", "{\"note\":\"kept\"")]
    public void JsonThatIsCut_IsKeptToItsLastWholeValue_AndSaysSo(string payload, string kept)
    {
        Assert.True(PayloadSecretMasker.TryMaskPayload(payload, out var masked, out var leftOut));
        Assert.Equal(kept, masked);
        Assert.Equal(PayloadSecretMasker.RestLeftOut, leftOut);
    }

    // Wherever a body is cut, no part of what is private in it is there.
    [Fact]
    public void ABodyCutAnywhere_ShowsNoPartOfASecret()
    {
        const string body = "{\"note\":\"a\",\"password\":\"hunter2\",\"in\":\"{\\\"secret\\\":\\\"hunter2\\\"}\",\"taxFileNumber\":\"QQ123456C\",\"people\":[{\"pass\\u0077ord\":[\"hunter2\"],\"ssn\":78051120}]}";

        for (var length = 1; length <= body.Length; length++)
            Assert.DoesNotMatch("hu|QQ1|7805", PayloadSecretMasker.MaskPayload(body[..length]));
    }

    [Theory]
    [InlineData("TFN 123\u00A0456\u00A0782")]
    [InlineData("TFN 123\u2009456\u202F782")]
    [InlineData("gave 123\u200B456\u200B782")]
    [InlineData("{\"note\":\"TFN 123\\u00a0456\\u00a0782\"}")]
    [InlineData("SSN 078\u00A005\u00A01120")]
    public void ANumberSpacedWithAnotherKindOfSpace_IsMasked(string payload)
    {
        Assert.Contains(PayloadSecretMasker.TaxNumberMask, PayloadSecretMasker.MaskPayload(payload), StringComparison.Ordinal);
    }

    [Fact]
    public void ABodyNestedTooDeep_OrOfTooManyStringsThatOnlyLookLikeJson_IsLeftOutWhole()
    {
        Assert.False(PayloadSecretMasker.TryMaskPayload(new string('[', 65) + "{\"password\":\"hunter2\"}" + new string(']', 65), out _));
        Assert.False(PayloadSecretMasker.TryMaskPayload($"[{string.Join(',', Enumerable.Repeat("\"{\\\"a}\"", 101))}]", out _));
        Assert.True(PayloadSecretMasker.TryMaskPayload($"[{string.Join(',', Enumerable.Repeat("\"{name}\"", 5000))}]", out _));
    }

    [Fact]
    public async Task ABodyThatCannotBeRead_IsArchivedAsLeftOut_AndTheRequestGoesOn()
    {
        var store = new InMemoryPayloadArchiveStore();
        var options = Microsoft.Extensions.Options.Options.Create(new PayloadCaptureOptions());
        var sink = new PayloadCaptureSink(store, new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance);

        var record = await sink.CaptureAsync(new PayloadCaptureRequest { Channel = "http", Operation = "POST /api/v1/orders", ContentType = "application/json", Payload = "{\"note\":\"\\ud800\",\"password\":\"hunter2\"}" }, CancellationToken.None);

        Assert.Equal((PayloadSecretMasker.LeftOut, PayloadSecretMasker.LeftOut), (record!.Payload, record.PayloadSkipReason));
        Assert.DoesNotContain(store.Lines.Values.SelectMany(lines => lines), line => line.Contains("hunter2", StringComparison.Ordinal));
    }
}
