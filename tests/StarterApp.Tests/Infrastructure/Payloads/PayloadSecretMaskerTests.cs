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

    // Half a surrogate pair and a name given twice are read past: only what is private goes, and the rest keeps its bytes.
    [Theory]
    [InlineData("{\"note\":\"\\ud800\",\"password\":\"hunter2\"}", "{\"note\":\"\\ud800\",\"password\":\"***SECRET***\"}")]
    [InlineData("{\"\\ud800\":1,\"password\":\"hunter2\"}", "{\"\\ud800\":1,\"password\":\"***SECRET***\"}")]
    [InlineData("{\"a\":1,\"a\":2,\"password\":{\"value\":\"hunter2\"}}", "{\"a\":1,\"a\":2,\"password\":\"***SECRET***\"}")]
    [InlineData("{ \"n\" : 1.0,\n\t\"password\" : \"hunter2\" }", "{ \"n\" : 1.0,\n\t\"password\" : \"***SECRET***\" }")]
    public void ABodyWithOddJson_LosesOnlyWhatIsPrivate(string payload, string kept)
    {
        Assert.True(PayloadSecretMasker.TryMaskPayload(payload, out var masked, out var leftOut));
        Assert.Equal(kept, masked);
        Assert.Null(leftOut);
    }

    // A secret's name before a list or an object with no end takes the rest with it, and the record says so.
    [Theory]
    [InlineData("{\"token\": {\"a\":1, \"note\":\"kept?\"", "{\"token\": \"***SECRET***\"")]
    [InlineData("\"token\": { and then a page of words", "\"token\": \"***SECRET***\"")]
    [InlineData("data: {\"tfns\":[\"123456782\", \"note\"", "data: {\"tfns\":\"***TAXNUM***\"")]
    public void ASecretWithNoEnd_MasksTheRest_AndSaysSo(string payload, string kept)
    {
        Assert.True(PayloadSecretMasker.TryMaskPayload(payload, out var masked, out var leftOut));
        Assert.Equal((kept, PayloadSecretMasker.RestMasked), (masked, leftOut));
    }

    // Each was let through by the reading before this one: the serialiser's own escapes, in a string of a string.
    [Theory]
    [InlineData("password=S3CRET-VALUE")]
    [InlineData("{\"pin\":\"S3CRET-VALUE\"}")]
    [InlineData("4111111111111111")]
    [InlineData("876543210")]
    public void AStringInAStringInAString_IsRead(string text)
    {
        var body = text;
        for (var strings = 1; strings <= 3; strings++)
        {
            body = JsonSerializer.Serialize(body);
            Assert.DoesNotMatch("S3CRET-V|41111111|87654", PayloadSecretMasker.MaskPayload(body));
            Assert.DoesNotMatch("S3CRET-V|41111111|87654", PayloadSecretMasker.MaskPayload(JsonSerializer.Serialize(new { body })));
        }
    }

    // JSON the capture cut at its size limit is read as far as a reader gets, and the value it was in is dropped whole.
    [Theory]
    [InlineData("{\"note\":\"kept\",\"password\":\"hunt", "{\"note\":\"kept\"")]
    [InlineData("{\"note\":\"kept\",\"taxFileNumber\":\"QQ 12 34", "{\"note\":\"kept\"")]
    [InlineData("{\"note\":\"kept\",\"taxFileNumber\":12345678", "{\"note\":\"kept\"")]
    [InlineData("{\"pass\\u0077ord\":\"hunter2\",\"note\":\"cut sho", "{\"pass\\u0077ord\":\"***SECRET***\"")]
    [InlineData("{\"password\":{\"value\":\"hunter2\"},\"rest\":\"cut sho", "{\"password\":\"***SECRET***\"")]
    [InlineData("{\"list\":[{\"password\":\"hunter2\",\"a\":1},{\"password\":\"hun", "{\"list\":[{\"password\":\"***SECRET***\",\"a\":1},{")]
    [InlineData("{\"tfns\":[\"078-05-1120\",\"078-05", "{\"tfns\":\"***TAXNUM***\"")]
    [InlineData("She gave her TFN, 123 45", "She gave her TFN,")]
    public void JsonTheCaptureCut_IsKeptToItsLastWholeValue_AndSaysSo(string payload, string kept)
    {
        Assert.True(PayloadSecretMasker.TryMaskPayload(payload, out var masked, out var leftOut, isCut: true));
        Assert.Equal(kept, masked);
        Assert.Equal(PayloadSecretMasker.RestLeftOut, leftOut);
    }

    // Sent as it is, wrong or not whole: nothing of it goes but what is private.
    [Theory]
    [InlineData("{\"note\":\"kept\" \"password\":\"hunter2\"}", "{\"note\":\"kept\" \"password\":\"***SECRET***\"}")]
    [InlineData("{\"inner\":\"{\\\"note\\\":1,\\\"password\\\":\\\"hunt\",\"note\":\"kept\"}", "{\"inner\":\"{\\\"note\\\":1,\\\"password\\\":\\\"***SECRET***\",\"note\":\"kept\"}")]
    [InlineData("{\"inner\":\"{\\\"note\\\":\\\"\\\\ud800\\\",\\\"password\\\":\\\"hunter2\\\"}\",\"note\":\"kept\"}", "{\"inner\":\"{\\\"note\\\":\\\"\\\\ud800\\\",\\\"password\\\":\\\"***SECRET***\\\"}\",\"note\":\"kept\"}")]
    [InlineData("data: {\"pass\\u0077ord\": [\"hunter2\", {\"a\":\"]\"}], \"note\":\"kept\"}", "data: {\"pass\\u0077ord\": \"***SECRET***\", \"note\":\"kept\"}")]
    [InlineData("He wrote \"password\": \"hunter2\" on a card", "He wrote \"password\": \"***SECRET***\" on a card")]
    [InlineData("He wrote \"password\": \"hunter2 on a card\nand rang off", "He wrote \"password\": \"***SECRET***\nand rang off")]
    public void WhatWasSentWrong_IsKeptWhole_ButForWhatIsPrivate(string payload, string kept)
    {
        Assert.True(PayloadSecretMasker.TryMaskPayload(payload, out var masked, out var leftOut));
        Assert.Equal(kept, masked);
        Assert.Null(leftOut);
    }

    // However it begins, a note is a note, alone or in a field, once or two hundred times.
    [Theory]
    [InlineData("{brace} at the start")]
    [InlineData("{} is what she typed, and } after it")]
    [InlineData("{\"quoted\"} the form said, and closed")]
    [InlineData("{\"asked\":\"yes\"} was on the slip")]
    [InlineData("[ ] Ring her back")]
    [InlineData("[1, 2")]
    [InlineData("[1] Rang; see also [2]")]
    [InlineData("[10-20]")]
    [InlineData("[true] story")]
    [InlineData("[\"Ada\" and \"Ben\"]")]
    [InlineData("\"Not today\", she said")]
    [InlineData("\"Not today\"")]
    [InlineData("\"Name\": the box she left empty")]
    [InlineData("\"Password\": the box she left empty")]
    [InlineData("400 a week, she said, for 12 weeks")]
    [InlineData("-5 degrees")]
    [InlineData("data: none given")]
    [InlineData("data:[1] and more")]
    [InlineData("null and void")]
    [InlineData("\uFEFF[1] from a file")]
    [InlineData("a \\ and a \" and a \\\" alone")]
    public void OrdinaryWords_AreKeptWhole(string note)
    {
        foreach (var body in new[] { note, JsonSerializer.Serialize(new { note }), JsonSerializer.Serialize(Enumerable.Repeat(note, 200)), "data: " + JsonSerializer.Serialize(new { note }) + "\n\n" })
        {
            Assert.True(PayloadSecretMasker.TryMaskPayload(body, out var masked, out var leftOut));
            Assert.Equal(body, masked);
            Assert.Null(leftOut);
        }
    }

    // Wherever a body is cut, whoever cut it, and wherever its JSON stands, no part of what is private in it is there.
    [Theory]
    [InlineData("")]
    [InlineData("\uFEFF")]
    [InlineData("data: ")]
    [InlineData("event: made\ndata:")]
    [InlineData("root string")]
    [InlineData("root string in a root string")]
    [InlineData("root string as the serialiser writes it")]
    [InlineData("root string as the serialiser writes it, in a root string")]
    public void ABodyCutAnywhere_ShowsNoPartOfASecret(string before)
    {
        const string json = "{\"note\":\"a\",\"password\":\"hunter2\",\"in\":\"{\\\"secret\\\":\\\"hun\\\\\\\"ter2\\\"}\",\"taxFileNumber\":\"QQ123456C\",\"people\":[{\"pass\\u0077ord\":[\"hunter2\"],\"ssn\":78051120}],\"api_key\": {\"v\":\"hunter2\"}}";
        var body = before.StartsWith("root", StringComparison.Ordinal) ? JsonSerializer.Serialize(json, before.Contains("serialiser", StringComparison.Ordinal) ? null : Plainly) : before + json;
        if (before.EndsWith("in a root string", StringComparison.Ordinal))
            body = JsonSerializer.Serialize(body, before.Contains("serialiser", StringComparison.Ordinal) ? null : Plainly);

        for (var length = 1; length <= body.Length; length++)
            foreach (var isCut in new[] { true, false })
            {
                Assert.True(PayloadSecretMasker.TryMaskPayload(body[..length], out var masked, out _, isCut));
                Assert.DoesNotMatch("hu|ter2|QQ1|7805", masked);
            }
    }

    private static readonly JsonSerializerOptions Plainly = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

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
    public void ABodyNestedTooDeep_IsLeftOutWhole_AndOneOfManyStringsThatOnlyLookLikeJson_IsNot()
    {
        Assert.False(PayloadSecretMasker.TryMaskPayload(new string('[', 65) + "{\"password\":\"hunter2\"}" + new string(']', 65), out _));
        Assert.True(PayloadSecretMasker.TryMaskPayload($"[{string.Join(',', Enumerable.Repeat("\"{\\\"a}\"", 101))},\"{{\\\"password\\\":\\\"hunter2\\\"}}\"]", out var many));
        Assert.DoesNotContain("hunter2", many, StringComparison.Ordinal);
        Assert.True(PayloadSecretMasker.TryMaskPayload($"[{string.Join(',', Enumerable.Repeat("\"{name}\"", 5000))}]", out _));
    }

    // The capture stops at a number of characters, and may stop between the two halves of one.
    [Theory]
    [InlineData("{\"orderId\":7,\"note\":\"cut in a face \uD83D")]
    [InlineData("\uDE00")]
    public async Task HalfACharacter_CostsNoRecord(string body)
    {
        var store = new InMemoryPayloadArchiveStore();
        var options = Microsoft.Extensions.Options.Options.Create(new PayloadCaptureOptions());
        var sink = new PayloadCaptureSink(store, new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance);

        foreach (var isCut in new[] { false, true })
            Assert.NotNull(await sink.CaptureAsync(new PayloadCaptureRequest { Channel = "http", Operation = "POST /api/v1/orders", ContentType = "application/json", Payload = body, PayloadTruncated = isCut }, CancellationToken.None));
    }

    [Fact]
    public async Task ABodyThatCannotBeRead_IsArchivedAsLeftOut_AndTheRequestGoesOn()
    {
        var store = new InMemoryPayloadArchiveStore();
        var options = Microsoft.Extensions.Options.Options.Create(new PayloadCaptureOptions());
        var sink = new PayloadCaptureSink(store, new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance);

        var record = await sink.CaptureAsync(new PayloadCaptureRequest { Channel = "http", Operation = "POST /api/v1/orders", ContentType = "application/json", Payload = new string('[', 65) + "{\"password\":\"hunter2\"}" }, CancellationToken.None);

        Assert.Equal((PayloadSecretMasker.LeftOut, PayloadSecretMasker.LeftOut), (record!.Payload, record.PayloadSkipReason));
        Assert.DoesNotContain(store.Lines.Values.SelectMany(lines => lines), line => line.Contains("hunter2", StringComparison.Ordinal));
    }
}
