using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

public class PayloadCaptureTests
{
    [Fact]
    public void BuildArchiveBlobName_ShouldUseDateHourMinuteAndCorrelation()
    {
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 59, TimeSpan.Zero);

        var blobName = PayloadBlobNaming.BuildArchiveBlobName(timestamp, "case-123");

        Assert.Equal("archive/2026-05-03/04/07/case-123.jsonl", blobName);
    }

    [Fact]
    public void BuildEntityIndexBlobName_ShouldUseEntityDateHourMinuteAndCorrelation()
    {
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 59, TimeSpan.Zero);

        var blobName = PayloadBlobNaming.BuildEntityIndexBlobName(timestamp, new PayloadEntityReference("customer", "42"), "case-123");

        Assert.Equal("entity-index/customer/42/2026-05-03/04/07/case-123.jsonl", blobName);
    }

    [Fact]
    public void Extract_WithManyDistinctIdProperties_ShouldCapReferencesAndFlagTruncation()
    {
        // A hostile body packed with thousands of distinct *Id properties must not fan out into thousands
        // of serial blob round trips: the extractor caps the reference count and signals truncation.
        var properties = Enumerable.Range(0, 10_000).Select(i => $"\"a{i}Id\":{i}");
        var payload = "{" + string.Join(",", properties) + "}";
        var request = new PayloadCaptureRequest
        {
            Operation = "POST /api/v1/orders",
            Channel = "http",
            ContentType = "application/json",
            Payload = payload
        };

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, out var truncated);

        Assert.True(truncated);
        Assert.Equal(64, references.Count);
    }

    [Fact]
    public void Extract_WithFewReferences_ShouldNotTruncate()
    {
        var request = new PayloadCaptureRequest
        {
            Operation = "POST /api/v1/orders",
            Channel = "http",
            ContentType = "application/json",
            Payload = """{"customerId":42,"productId":7}"""
        };

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, out var truncated);

        Assert.False(truncated);
        Assert.True(references.Count <= 64);
    }

    [Fact]
    public void Extract_WithSensitivePropertyNames_ShouldNotEmitThemAsEntityReferences()
    {
        // Entity references become blob path segments and are echoed verbatim in Information logs,
        // so *Id properties matching SensitivePropertyNames must never become references.
        var request = new PayloadCaptureRequest
        {
            Operation = "POST /api/v1/customers",
            Channel = "http",
            ContentType = "application/json",
            Payload = """{"nationalId":"123-45-6789","ssnId":"987654321","passportId":"PA1234567","customerId":42}"""
        };

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, out _);

        Assert.DoesNotContain(references, reference => reference.EntityType == "national");
        Assert.DoesNotContain(references, reference => reference.EntityType == "ssn");
        Assert.DoesNotContain(references, reference => reference.EntityType == "passport");
        Assert.Contains(references, reference => reference.EntityType == "customer" && reference.EntityId == "42");
    }

    [Fact]
    public void Extract_WithBenignNamedIdCarryingAnEmail_ShouldNotEmitItAsEntityReference()
    {
        var request = new PayloadCaptureRequest
        {
            Operation = "POST /api/v1/customers",
            Channel = "http",
            ContentType = "application/json",
            Payload = """{"externalId":"john.doe@acme.com","customerId":42}"""
        };

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, out _);

        Assert.DoesNotContain(references, reference => reference.EntityId.Contains("acme", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(references, reference => reference.EntityId.Contains("john", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(references, reference => reference.EntityType == "customer" && reference.EntityId == "42");
    }

    [Theory]
    [InlineData("""{"externalId":"Priya Sharma 0412 345 678"}""")]
    [InlineData("""{"externalId":"0412345678"}""")]
    [InlineData("""{"externalId":"Priya Sharma"}""")]
    [InlineData("""{"externalId":"priya.sharma@example.com"}""")]
    public void Extract_WithAnIdThatReadsLikeAPersonOrAPhoneNumber_DoesNotIndexIt(string payload)
    {
        var request = new PayloadCaptureRequest { Operation = "POST /api/v1/customers", Channel = "http", ContentType = "application/json", Payload = payload };

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, out _);

        Assert.DoesNotContain(references, reference => reference.EntityType == "external");
    }

    [Theory]
    [InlineData("""{"externalId":"acme-portal-4471"}""", "external", "acme-portal-4471")]
    [InlineData("""{"orderId":"12345678-1234-7000-8000-000000000000"}""", "order", "12345678-1234-7000-8000-000000000000")]
    [InlineData("""{"orderId":"01ARZ3NDEKTSV4RRFFQ69G5FAV"}""", "order", "01ARZ3NDEKTSV4RRFFQ69G5FAV")]
    public void Extract_WithAnOpaqueId_IndexesIt(string payload, string entityType, string entityId)
    {
        var request = new PayloadCaptureRequest { Operation = "POST /api/v1/customers", Channel = "http", ContentType = "application/json", Payload = payload };

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, out _);

        Assert.Contains(references, reference => reference.EntityType == entityType && reference.EntityId == entityId);
    }

    [Fact]
    public void Extract_WithDotOnlyIdValue_ShouldNotEmitPathTraversalReference()
    {
        var request = new PayloadCaptureRequest
        {
            Operation = "POST /api/v1/products",
            Channel = "http",
            ContentType = "application/json",
            Payload = """{"productId":"..","customerId":42}"""
        };

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, out _);

        Assert.DoesNotContain(references, reference => reference.EntityId.All(character => character == '.'));
        Assert.Contains(references, reference => reference.EntityType == "customer" && reference.EntityId == "42");
    }

    [Fact]
    public void Extract_WithLowercaseIdSuffixWords_ShouldNotEmitJunkReferences()
    {
        // "paid"/"valid" end in lowercase "id" — an OrdinalIgnoreCase suffix match would mint
        // junk entity types ("pa", "val"). Only a real "Id"/"_id" suffix marks an identifier.
        var request = new PayloadCaptureRequest
        {
            Operation = "POST /api/v1/orders",
            Channel = "http",
            ContentType = "application/json",
            Payload = """{"paid":"yes","valid":"true","order_id":"a1b2","productId":7}"""
        };

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, out _);

        Assert.DoesNotContain(references, reference => reference.EntityType == "pa");
        Assert.DoesNotContain(references, reference => reference.EntityType == "val");
        Assert.Contains(references, reference => reference.EntityType == "order" && reference.EntityId == "a1b2");
        Assert.Contains(references, reference => reference.EntityType == "product" && reference.EntityId == "7");
    }

    [Fact]
    public void Extract_WithCustomSensitiveNames_ShouldHonorConfiguredList()
    {
        var request = new PayloadCaptureRequest
        {
            Operation = "POST /api/v1/orders",
            Channel = "http",
            ContentType = "application/json",
            Payload = """{"loyaltyId":"L-1","customerId":42}"""
        };

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, ["loyalty"], out _);

        Assert.DoesNotContain(references, reference => reference.EntityType == "loyalty");
        Assert.Contains(references, reference => reference.EntityType == "customer");
    }

    [Fact]
    public void JsonPayloadRedactor_ShouldMaskSensitiveJsonFieldsAndKeepOtherValues()
    {
        var redactor = new JsonPayloadRedactor(Options.Create(new PayloadCaptureOptions { LogKeptFieldNames = ["total"] }));

        var redacted = redactor.Redact("""{"name":"Ada","email":"ada@example.com","total":42}""", "application/json");

        Assert.Contains("***REDACTED***", redacted);
        Assert.DoesNotContain("ada@example.com", redacted);
        Assert.Contains("\"total\":42", redacted);
    }

    [Theory]
    [InlineData("mobile", "0412345678")]
    [InlineData("grossAnnualIncome", "123456")]
    [InlineData("baseSalary", "98765")]
    [InlineData("dob", "1990-01-31")]
    [InlineData("dateOfBirth", "1990-01-31")]
    [InlineData("bsb", "062-000")]
    [InlineData("accountNumber", "12345678")]
    [InlineData("bankAccount", "062000 12345678")]
    public void JsonPayloadRedactor_MasksPersonalAndFinancialFieldsByDefault(string field, string value)
    {
        // Listed as kept by mistake, a sensitive name is still masked.
        var redactor = new JsonPayloadRedactor(Options.Create(new PayloadCaptureOptions { LogKeptFieldNames = ["total", field] }));

        var redacted = redactor.Redact($$"""{"{{field}}":"{{value}}","total":42}""", "application/json");

        Assert.DoesNotContain(value, redacted);
        Assert.Contains("\"total\":42", redacted);
    }

    [Fact]
    public void ConfiguredSensitiveNames_AddToTheDefaults()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["PayloadCapture:SensitivePropertyNames:0"] = "employeeNumber" })
            .Build();
        var options = new PayloadCaptureOptions();
        configuration.GetSection("PayloadCapture").Bind(options);
        var redactor = new JsonPayloadRedactor(Options.Create(options));

        var redacted = redactor.Redact("""{"employeeNumber":"E-77","email":"ada@example.com","total":42}""", "application/json");

        Assert.DoesNotContain("E-77", redacted);
        Assert.DoesNotContain("ada@example.com", redacted);
    }

    [Fact]
    public void JsonPayloadRedactor_ShouldMaskSensitiveSubstringFieldsAndEmailsInsideJsonStrings()
    {
        var redactor = new JsonPayloadRedactor(Options.Create(new PayloadCaptureOptions { LogKeptFieldNames = ["customerEmail", "notes", "profile", "ownerName", "total"] }));

        var redacted = redactor.Redact(
            """{"customerEmail":"ada@example.com","notes":"Contact ada@example.com today","profile":{"ownerName":"Ada"},"total":42}""",
            "application/json");

        Assert.DoesNotContain("ada@example.com", redacted);
        Assert.DoesNotContain("Ada", redacted);
        Assert.Contains("\"total\":42", redacted);
    }

    [Fact]
    public void JsonPayloadRedactor_ShouldWalkJsonArraysWithoutReparentingNodes()
    {
        var redactor = new JsonPayloadRedactor(Options.Create(new PayloadCaptureOptions { LogKeptFieldNames = ["items", "productId", "notes"] }));

        var redacted = redactor.Redact(
            """{"items":[{"productId":12,"notes":"email ops@example.com"},{"productId":13}]}""",
            "application/json");

        Assert.DoesNotContain("ops@example.com", redacted);
        Assert.Contains("\"productId\":12", redacted);
        Assert.Contains("\"productId\":13", redacted);
    }

    [Fact]
    public async Task CaptureAsync_ShouldWriteFullPayloadToArchiveAndAuditWithCorrelationAndTime()
    {
        var store = new InMemoryPayloadArchiveStore();
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero);
        var sink = CreateSink(store, timestamp);

        await sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "inbound",
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = "application/json",
            Payload = """{"name":"Ada","email":"ada@example.com","total":42}"""
        }, CancellationToken.None);

        var archiveEntry = store.Lines.Single(pair => pair.Key == "archive/2026-05-03/04/07/case-123.jsonl");
        var auditEntry = store.Lines.Single(pair => pair.Key == "audit/2026-05-03/04/07/payload-audit.jsonl");

        using var archiveJson = JsonDocument.Parse(archiveEntry.Value.Single());
        using var auditJson = JsonDocument.Parse(auditEntry.Value.Single());

        Assert.Equal("case-123", archiveJson.RootElement.GetProperty("correlationId").GetString());
        Assert.Equal("2026-05-03T04:07:00+00:00", archiveJson.RootElement.GetProperty("timestampUtc").GetString());
        Assert.Contains("ada@example.com", archiveJson.RootElement.GetProperty("payload").GetString());
        Assert.Equal(archiveJson.RootElement.GetProperty("archiveBlobName").GetString(), auditJson.RootElement.GetProperty("archiveBlobName").GetString());
    }

    [Fact]
    public async Task CaptureAsync_WhenOnlyTheAuditAppendFails_IsNonFatal_EvenUnderFailClosed()
    {
        // The audit stream is best-effort by design: the archive append above it is the durable
        // FailClosed record, and the shared per-minute fan-in blob must never become a second
        // serial failure point that fails traffic or pauses the outbox.
        var store = new AuditFailingPayloadArchiveStore();
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero);
        var sink = CreateSink(store, timestamp, new PayloadCaptureOptions
        {
            HttpFailureMode = PayloadCaptureFailureMode.FailClosed,
            ServiceBusFailureMode = PayloadCaptureFailureMode.FailClosed
        });

        var result = await sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "outbound",
            Channel = "servicebus",
            Operation = "order.created.v1",
            ContentType = "application/json",
            Payload = """{"ok":true}"""
        }, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Contains("archive/2026-05-03/04/07/case-123.jsonl", store.Inner.Lines.Keys);
        Assert.DoesNotContain(store.Inner.Lines.Keys, key => key.StartsWith("audit/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CaptureAsync_WithNullStore_ShouldReturnNullWithoutClaimingCapture()
    {
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero);
        var sink = CreateSink(new NullPayloadArchiveStore(), timestamp);

        var result = await sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "inbound",
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = "application/json",
            Payload = """{"name":"Ada"}"""
        }, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task CaptureAsync_WithNullStore_AndServiceBusFailClosed_ShouldThrow()
    {
        // #78: a missing archive store must not silently fail open under FailClosed — the null-store
        // shortcut must still honor the channel's failure policy.
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero);
        var sink = CreateSink(new NullPayloadArchiveStore(), timestamp, new PayloadCaptureOptions
        {
            ServiceBusFailureMode = PayloadCaptureFailureMode.FailClosed
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "outbound",
            Channel = "servicebus",
            Operation = "order.created.v1",
            ContentType = "application/json",
            Payload = """{"orderId":"1"}"""
        }, CancellationToken.None));
    }

    [Fact]
    public async Task CaptureAsync_WhenArchiveWriteFails_FailsOpenForHttpButFailsClosedForServiceBus()
    {
        // Per-channel policy: an audit-store outage must not take down synchronous HTTP traffic
        // (FailOpen), but the background Service Bus/outbox path refuses to proceed (FailClosed).
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero);
        var sink = CreateSink(new ThrowingPayloadArchiveStore(), timestamp, new PayloadCaptureOptions
        {
            HttpFailureMode = PayloadCaptureFailureMode.FailOpen,
            ServiceBusFailureMode = PayloadCaptureFailureMode.FailClosed
        });

        var httpResult = await sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "inbound",
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = "application/json",
            Payload = """{"name":"Ada"}"""
        }, CancellationToken.None);
        Assert.Null(httpResult);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "outbound",
            Channel = "servicebus",
            Operation = "order.created.v1",
            ContentType = "application/json",
            Payload = """{"orderId":"1"}"""
        }, CancellationToken.None));
    }

    [Fact]
    public async Task CaptureAsync_WhenArchiveWriteFailsAndFailureModeIsFailOpen_ShouldReturnNull()
    {
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero);
        var sink = CreateSink(new ThrowingPayloadArchiveStore(), timestamp, new PayloadCaptureOptions
        {
            HttpFailureMode = PayloadCaptureFailureMode.FailOpen
        });

        var result = await sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "inbound",
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = "application/json",
            Payload = """{"name":"Ada"}"""
        }, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task CaptureAsync_WhenArchiveWriteFailsAndFailureModeIsFailClosed_ShouldThrow()
    {
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero);
        var sink = CreateSink(new ThrowingPayloadArchiveStore(), timestamp, new PayloadCaptureOptions
        {
            HttpFailureMode = PayloadCaptureFailureMode.FailClosed
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "inbound",
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = "application/json",
            Payload = """{"name":"Ada"}"""
        }, CancellationToken.None));
    }

    [Fact]
    public async Task CaptureAsync_WhenRedactionFails_ShouldStillArchiveAndSuppressOperationalPayload()
    {
        var store = new InMemoryPayloadArchiveStore();
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero);
        var options = Options.Create(new PayloadCaptureOptions { HttpFailureMode = PayloadCaptureFailureMode.FailClosed });
        var sink = new PayloadCaptureSink(
            store,
            new ThrowingPayloadRedactor(),
            new FixedTimeProvider(timestamp),
            options,
            new LoggerFactory().CreateLogger<PayloadCaptureSink>());

        var result = await sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "inbound",
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = "application/json",
            Payload = """{"email":"ada@example.com"}"""
        }, CancellationToken.None);

        Assert.NotNull(result);
        var archiveEntry = store.Lines.Single(pair => pair.Key == "archive/2026-05-03/04/07/case-123.jsonl");
        Assert.Contains("ada@example.com", archiveEntry.Value.Single());
    }

    [Fact]
    public async Task CaptureAsync_ShouldMaskSensitiveQueryStringValuesInArchiveMetadataButKeepBenignParams()
    {
        var store = new InMemoryPayloadArchiveStore();
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero);
        var sink = CreateSink(store, timestamp);

        await sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "inbound",
            Channel = "http",
            Operation = "GET /api/v1/products",
            ContentType = "application/json",
            Payload = """{"ok":true}""",
            Metadata = new Dictionary<string, string>
            {
                ["method"] = "GET",
                ["path"] = "/api/v1/products",
                ["queryString"] = "?page=2&pageSize=50&token=secret-abc-123&email=ada@example.com&search=ada%20lovelace"
            }
        }, CancellationToken.None);

        var archiveEntry = store.Lines.Single(pair => pair.Key == "archive/2026-05-03/04/07/case-123.jsonl");
        var auditEntry = store.Lines.Single(pair => pair.Key == "audit/2026-05-03/04/07/payload-audit.jsonl");
        var archiveLine = archiveEntry.Value.Single();

        using var archiveJson = JsonDocument.Parse(archiveLine);
        var queryString = archiveJson.RootElement.GetProperty("metadata").GetProperty("queryString").GetString();

        Assert.NotNull(queryString);
        Assert.Contains("page=2", queryString);
        Assert.Contains("pageSize=50", queryString);
        Assert.Contains("token=[REDACTED]", queryString);
        Assert.Contains("email=[REDACTED]", queryString);
        // A search box takes a name, an email or a phone number, so what was typed is not kept.
        Assert.Contains("search=[REDACTED]", queryString);
        Assert.DoesNotContain("lovelace", queryString);

        // Sensitive values must not survive anywhere in the archive or audit blob metadata.
        Assert.DoesNotContain("secret-abc-123", archiveLine);
        Assert.DoesNotContain("ada@example.com", archiveLine);
        Assert.DoesNotContain("secret-abc-123", auditEntry.Value.Single());
    }

    [Fact]
    public async Task CaptureAsync_MasksTheCodeAndStateOfASignInCallback_AndKeepsAStateThatIsOnlyAFilter()
    {
        var store = new InMemoryPayloadArchiveStore();
        var sink = CreateSink(store, new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero));

        foreach (var (correlationId, path, queryString) in new[]
        {
            ("callback-1", "/api/auth/callback", "?code=the-authorization-code&state=the-sign-in-state"),
            ("filter-1", "/api/v1/products", "?state=active&page=2"),
        })
        {
            await sink.CaptureAsync(new PayloadCaptureRequest
            {
                CorrelationId = correlationId,
                Direction = "inbound",
                Channel = "http",
                Operation = $"GET {path}",
                ContentType = "application/json",
                Payload = """{"ok":true}""",
                Metadata = new Dictionary<string, string> { ["method"] = "GET", ["path"] = path, ["queryString"] = queryString },
            }, CancellationToken.None);
        }

        var written = string.Join('\n', store.Lines.SelectMany(pair => pair.Value));
        Assert.Contains("code=[REDACTED]&state=[REDACTED]", ArchivedQueryString(store, "callback-1"));
        Assert.DoesNotContain("the-authorization-code", written);
        Assert.DoesNotContain("the-sign-in-state", written);
        Assert.Equal("?state=active&page=2", ArchivedQueryString(store, "filter-1"));

        static string ArchivedQueryString(InMemoryPayloadArchiveStore store, string correlationId)
        {
            using var archived = JsonDocument.Parse(store.Lines.Single(pair => pair.Key == $"archive/2026-05-03/04/07/{correlationId}.jsonl").Value.Single());
            return archived.RootElement.GetProperty("metadata").GetProperty("queryString").GetString()!;
        }
    }

    [Fact]
    public async Task CaptureAsync_ShouldWriteEntityIndexWithPointersOnly()
    {
        var store = new InMemoryPayloadArchiveStore();
        var timestamp = new DateTimeOffset(2026, 5, 3, 4, 7, 0, TimeSpan.Zero);
        var sink = CreateSink(store, timestamp);

        await sink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = "case-123",
            Direction = "outbound",
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = "application/json",
            Payload = """{"id":42,"name":"Ada","email":"ada@example.com","total":42}""",
            Metadata = new Dictionary<string, string>
            {
                ["path"] = "/api/v1/customers",
                ["queryString"] = "?email=ada@example.com"
            }
        }, CancellationToken.None);

        var entityIndexEntry = store.Lines.Single(pair => pair.Key == "entity-index/customer/42/2026-05-03/04/07/case-123.jsonl");
        var entityIndexLine = entityIndexEntry.Value.Single();

        using var indexJson = JsonDocument.Parse(entityIndexLine);
        Assert.Equal("customer", indexJson.RootElement.GetProperty("entityType").GetString());
        Assert.Equal("42", indexJson.RootElement.GetProperty("entityId").GetString());
        Assert.Equal("archive/2026-05-03/04/07/case-123.jsonl", indexJson.RootElement.GetProperty("archiveBlobName").GetString());
        Assert.Equal("audit/2026-05-03/04/07/payload-audit.jsonl", indexJson.RootElement.GetProperty("auditBlobName").GetString());
        Assert.False(indexJson.RootElement.TryGetProperty("payload", out _));
        Assert.DoesNotContain("ada@example.com", entityIndexLine);

        var archiveEntry = store.Lines.Single(pair => pair.Key == "archive/2026-05-03/04/07/case-123.jsonl");
        using var archiveJson = JsonDocument.Parse(archiveEntry.Value.Single());
        var entityReference = archiveJson.RootElement.GetProperty("entityReferences").EnumerateArray().Single();
        Assert.Equal("customer", entityReference.GetProperty("entityType").GetString());
        Assert.Equal("42", entityReference.GetProperty("entityId").GetString());
    }

    [Fact]
    public async Task DeleteOlderThanAsync_ShouldDeleteArchiveAuditAndEntityIndexBlobsByPathTime()
    {
        var store = new InMemoryPayloadArchiveStore();
        await store.AppendLineAsync("archive/2026-05-01/01/00/case-old.jsonl", "{}", CancellationToken.None);
        await store.AppendLineAsync("audit/2026-05-01/01/00/payload-audit.jsonl", "{}", CancellationToken.None);
        await store.AppendLineAsync("entity-index/customer/42/2026-05-01/01/00/case-old.jsonl", "{}", CancellationToken.None);
        await store.AppendLineAsync("archive/2026-05-09/01/00/case-new.jsonl", "{}", CancellationToken.None);

        var result = await store.DeleteOlderThanAsync(new DateTimeOffset(2026, 5, 3, 0, 0, 0, TimeSpan.Zero), CancellationToken.None);

        Assert.Equal(1, result.ArchiveDeleted);
        Assert.Equal(1, result.AuditDeleted);
        Assert.Equal(1, result.EntityIndexDeleted);
        Assert.Contains("archive/2026-05-09/01/00/case-new.jsonl", store.Lines.Keys);
    }

    internal static PayloadCaptureSink CreateSink(IPayloadArchiveStore store, DateTimeOffset timestamp, PayloadCaptureOptions? captureOptions = null)
    {
        var options = Options.Create(captureOptions ?? new PayloadCaptureOptions());
        var logger = new LoggerFactory().CreateLogger<PayloadCaptureSink>();
        return new PayloadCaptureSink(store, new JsonPayloadRedactor(options), new FixedTimeProvider(timestamp), options, logger);
    }

    internal sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _timestamp;

        public FixedTimeProvider(DateTimeOffset timestamp)
        {
            _timestamp = timestamp;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _timestamp;
        }
    }

    private sealed class ThrowingPayloadArchiveStore : IPayloadArchiveStore
    {
        public Task AppendLineAsync(string blobName, string line, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("archive store unavailable");
        }

        public Task<PayloadArchiveDeleteResult> DeleteOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("archive store unavailable");
        }
    }

    // Fails ONLY audit-prefixed appends: proves the best-effort audit contract without disturbing
    // the durable archive path.
    private sealed class AuditFailingPayloadArchiveStore : IPayloadArchiveStore
    {
        public InMemoryPayloadArchiveStore Inner { get; } = new();

        public Task AppendLineAsync(string blobName, string line, CancellationToken cancellationToken)
        {
            if (blobName.StartsWith("audit/", StringComparison.Ordinal))
                throw new InvalidOperationException("audit blob unavailable");

            return Inner.AppendLineAsync(blobName, line, cancellationToken);
        }

        public Task<PayloadArchiveDeleteResult> DeleteOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken)
        {
            return Inner.DeleteOlderThanAsync(cutoffUtc, cancellationToken);
        }
    }

    private sealed class ThrowingPayloadRedactor : IPayloadRedactor
    {
        public string Redact(string payload, string? contentType)
        {
            throw new InvalidOperationException("redactor unavailable");
        }
    }

    [Fact]
    public void Extract_WithSensitiveRoutePathOrCallerSuppliedReferences_ShouldNotEmitThem()
    {
        // Capture runs before routing and authentication, so the path is attacker-controlled. The
        // route branch and the caller-supplied list must pass the same sensitive-name screen the
        // JSON body does, or GET /api/v1/nationalId/{value} publishes {value} as a blob path segment.
        var request = new PayloadCaptureRequest
        {
            Operation = "GET /api/v1/nationalId/123-45-6789",
            Channel = "http",
            ContentType = "application/json",
            Metadata = { ["path"] = "/api/v1/nationalId/123-45-6789" },
            EntityReferences = { new PayloadEntityReference("passportId", "PA1234567"), new PayloadEntityReference("order", "77") }
        };

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, out _);

        Assert.DoesNotContain(references, reference => reference.EntityType.Contains("national", StringComparison.Ordinal));
        Assert.DoesNotContain(references, reference => reference.EntityId == "123-45-6789");
        Assert.DoesNotContain(references, reference => reference.EntityType.Contains("passport", StringComparison.Ordinal));
        Assert.Contains(references, reference => reference.EntityType == "order" && reference.EntityId == "77");
    }

    [Theory]
    [InlineData("POST /api/v1/passwords", null, "{\"id\":\"hunter2value\"}")]
    [InlineData("POST /api/v1/nationalIds", null, "{\"id\":\"123-45-6789\"}")]
    [InlineData("POST /capture", "/api/v1/nationalIds/abc", "{\"id\":\"SENTINEL-1\"}")]
    public void Extract_WithSensitiveResolvedEntityType_ShouldNotEmitABareIdUnderIt(string operation, string? path, string payload)
    {
        // A bare "id" takes its entity type from the first route segment, which is caller-controlled
        // and captured before routing. The property name "id" is not sensitive, so only the screen
        // on the resolved type stops /api/v1/nationalIds + {"id": ...} landing in an index path.
        var request = new PayloadCaptureRequest
        {
            Operation = operation,
            Channel = "http",
            ContentType = "application/json",
            Payload = payload
        };
        if (path is not null)
            request.Metadata["path"] = path;

        var references = PayloadEntityReferenceExtractor.Extract(request, 64, out _);

        Assert.Empty(references);
    }
}
