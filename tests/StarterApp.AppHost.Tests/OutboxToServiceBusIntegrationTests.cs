using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting.Testing;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Npgsql;

namespace StarterApp.AppHost.Tests;

[Collection("Aspire E2E")]
public class OutboxToServiceBusIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly AspireE2EFixture _fixture;

    public OutboxToServiceBusIntegrationTests(AspireE2EFixture fixture)
    {
        _fixture = fixture;
    }

    [AspireFact]
    public async Task CreateOrder_ShouldSucceedEndToEnd()
    {
        // Arrange
        var httpClient = _fixture.CreateApiClient();

        // Wait for API to be ready
        await PollForHealthyAsync(httpClient, "/health/ready");

        // Create a customer
        var customerResponse = await httpClient.PostAsJsonAsync("/api/v1/customers", new
        {
            Name = "Aspire Test Customer",
            Email = $"aspire-{Guid.NewGuid():N}@test.com"
        });
        customerResponse.EnsureSuccessStatusCode();
        var customer = await customerResponse.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        var customerId = customer.GetProperty("id").GetInt32();

        // Create a product
        var productResponse = await httpClient.PostAsJsonAsync("/api/v1/products", new
        {
            Name = "Aspire Test Product",
            Description = "Product for Aspire integration test",
            Price = 29.99m,
            Currency = "USD",
            Stock = 50
        });
        productResponse.EnsureSuccessStatusCode();
        var product = await productResponse.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        var productId = product.GetProperty("id").GetInt32();

        // Act — create an order (triggers domain event → outbox)
        var orderResponse = await httpClient.PostAsJsonAsync("/api/v1/orders", new
        {
            CustomerId = customerId,
            Items = new[] { new { ProductId = productId, Quantity = 2 } }
        });
        await EnsureSuccessWithBodyAsync(orderResponse);
        var order = await orderResponse.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        var orderId = order.GetProperty("id").GetGuid();
        Assert.NotEqual(Guid.Empty, orderId);

        // Assert — verify the order persisted correctly
        var getResponse = await httpClient.GetAsync($"/api/v1/orders/{orderId}");
        getResponse.EnsureSuccessStatusCode();
        var fetchedOrder = await getResponse.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        Assert.Equal("Pending", fetchedOrder.GetProperty("status").GetString());

        // Verify stock was decremented
        var getProductResponse = await httpClient.GetAsync($"/api/v1/products/{productId}");
        getProductResponse.EnsureSuccessStatusCode();
        var fetchedProduct = await getProductResponse.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        Assert.Equal(48, fetchedProduct.GetProperty("stock").GetInt32());
    }

    [AspireFact]
    public async Task HealthEndpoints_ShouldBeReachable()
    {
        // Arrange — anonymous on purpose: orchestrator probes carry no credentials, so a
        // regression that puts auth in front of readiness/liveness must fail HERE.
        var httpClient = _fixture.CreateAnonymousApiClient();

        // Wait for full readiness before checking all endpoints
        await PollForHealthyAsync(httpClient, "/health/ready");

        // Act & Assert — all health endpoints should respond
        var liveResponse = await httpClient.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);

        var aliveResponse = await httpClient.GetAsync("/alive");
        Assert.Equal(HttpStatusCode.OK, aliveResponse.StatusCode);

        var readyResponse = await httpClient.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode);
    }

    [AspireFact]
    public async Task CreateOrder_ShouldWriteAndProcessOutboxEvent()
    {
        // Arrange
        var app = _fixture.App;
        var httpClient = _fixture.CreateApiClient();
        await PollForHealthyAsync(httpClient, "/health/ready");

        // Create a customer
        var customerResponse = await httpClient.PostAsJsonAsync("/api/v1/customers", new
        {
            Name = "Outbox Test Customer",
            Email = $"outbox-{Guid.NewGuid():N}@test.com"
        });
        customerResponse.EnsureSuccessStatusCode();
        var customer = await customerResponse.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        var customerId = customer.GetProperty("id").GetInt32();

        // Create a product
        var productResponse = await httpClient.PostAsJsonAsync("/api/v1/products", new
        {
            Name = "Outbox Test Product",
            Description = "Product for outbox integration test",
            Price = 10.00m,
            Currency = "USD",
            Stock = 100
        });
        productResponse.EnsureSuccessStatusCode();
        var product = await productResponse.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        var productId = product.GetProperty("id").GetInt32();

        // Act — create an order (triggers domain event → outbox → Service Bus)
        var correlationId = $"order-flow-{Guid.NewGuid():N}";
        using var orderRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(new
            {
                CustomerId = customerId,
                Items = new[] { new { ProductId = productId, Quantity = 1 } }
            })
        };
        orderRequest.Headers.Add("X-Correlation-ID", correlationId);

        var orderResponse = await httpClient.SendAsync(orderRequest);
        await EnsureSuccessWithBodyAsync(orderResponse);
        var order = await orderResponse.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        var orderId = order.GetProperty("id").GetGuid();
        Assert.NotEqual(Guid.Empty, orderId);

        // Assert — query OutboxMessages directly via SQL, correlated to this specific order
        var connectionString = await app.GetConnectionStringAsync("database");
        Assert.NotNull(connectionString);

        // Poll until the outbox message for THIS order is created AND processed
        // The first send opens the AMQP link: on a loaded machine it can take the SDK's whole 60 s try, then the 60 s claim lock.
        var (outboxRowFound, processedOnUtc) = await PollForOutboxMessageAsync(
            connectionString, "order.created.v1", orderId, maxAttempts: 90, delayMs: 2000);

        Assert.True(outboxRowFound,
            $"OutboxMessages should contain a row with Type = 'order.created.v1' and OrderId = {orderId} in Payload");
        Assert.NotNull(processedOnUtc); // Proves the OutboxProcessor sent this specific event without a publish error

        var storageConnectionString = await app.GetConnectionStringAsync("payloadarchive");
        Assert.NotNull(storageConnectionString);

        // The assertions below are produced by the subscriber container, which the fixture
        // deliberately keeps out of the shared readiness gate (see AspireE2EFixture). Await it
        // here rather than rely on FunctionsContainerIntegrationTests having run first: the
        // published message waits on the subscription, so gating late costs nothing.
        await _fixture.EnsureFunctionsReadyAsync();

        var subscriberCaptureContent = await PollForBlobContentsAsync(
            storageConnectionString,
            "payload-observability",
            "archive/",
            correlationId,
            maxAttempts: 30,
            delayMs: 2000,
            content => content.Contains("\"operation\":\"OrderConfirmationEmailFunction\"", StringComparison.Ordinal) &&
                       content.Contains("\"operation\":\"InventoryReservationFunction\"", StringComparison.Ordinal));

        Assert.Contains("\"channel\":\"servicebus\"", subscriberCaptureContent);
        Assert.Contains("\"operation\":\"OrderConfirmationEmailFunction\"", subscriberCaptureContent);
        Assert.Contains("\"operation\":\"InventoryReservationFunction\"", subscriberCaptureContent);

        // The capture is written before the inbox; the claim commits only when the worker's own read of the order, on its own login, succeeded.
        Assert.True(await PollForInboxClaimAsync(connectionString, "OrderConfirmationEmailFunction", orderId, maxAttempts: 30, delayMs: 2000),
            $"The confirmation email subscriber never completed order {orderId}: its read through IWorkerOperations failed or the message dead-lettered (see the functions container's log).");
    }

    private static async Task<bool> PollForInboxClaimAsync(string connectionString, string consumer, Guid orderId, int maxAttempts, int delayMs)
    {
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT count(*)
                    FROM inbox_messages i
                    JOIN outbox_messages o ON i.message_id = o.id::text
                    WHERE i.consumer = @Consumer AND o.type = 'order.created.v1' AND o.payload LIKE '%' || @OrderId || '%'
                    """;
                command.Parameters.AddWithValue("Consumer", consumer);
                command.Parameters.AddWithValue("OrderId", orderId.ToString());
                if (Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) > 0)
                    return true;
            }
            catch (NpgsqlException) when (attempt < maxAttempts)
            {
            }

            await Task.Delay(delayMs);
        }

        return false;
    }

    [AspireFact]
    public async Task CreateCustomer_ShouldArchivePayloadsToAspireBlobStorage()
    {
        // Arrange
        var app = _fixture.App;
        var httpClient = _fixture.CreateApiClient();
        await PollForHealthyAsync(httpClient, "/health/ready");

        var correlationId = $"aspire-{Guid.NewGuid():N}";
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/customers")
        {
            Content = JsonContent.Create(new
            {
                Name = "Aspire Payload Customer",
                Email = $"{correlationId}@test.com"
            })
        };
        request.Headers.Add("X-Correlation-ID", correlationId);

        // Act
        var response = await httpClient.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var customer = await response.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        var customerId = customer.GetProperty("id").GetInt32();

        // Assert — AppHost must wire the Blob component so the API writes real archive/audit/entity-index blobs.
        var storageConnectionString = await app.GetConnectionStringAsync("payloadarchive");
        Assert.NotNull(storageConnectionString);

        // Archive blobs are correlation-bound but minute-bucketed (archive/{date}/{HH}/{mm}/{correlationId}.jsonl).
        // A single request's inbound and outbound captures can straddle a minute boundary and land in two
        // separate archive blobs, so assert over the union of all archive blobs for this correlation rather
        // than a single blob — otherwise the test races the clock near a minute rollover.
        var archiveContent = await PollForBlobContentsAsync(
            storageConnectionString,
            "payload-observability",
            "archive/",
            correlationId,
            maxAttempts: 30,
            delayMs: 2000,
            contentPredicate: text =>
                text.Contains($"{correlationId}@test.com", StringComparison.Ordinal) &&
                text.Contains("\"direction\":\"inbound\"", StringComparison.Ordinal) &&
                text.Contains("\"direction\":\"outbound\"", StringComparison.Ordinal));
        Assert.Contains($"{correlationId}@test.com", archiveContent);

        var (auditBlobName, auditContent) = await PollForBlobContentAsync(
            storageConnectionString,
            "payload-observability",
            "audit/",
            correlationId,
            maxAttempts: 30,
            delayMs: 2000);

        var (entityIndexBlobName, entityIndexContent) = await PollForBlobContentAsync(
            storageConnectionString,
            "payload-observability",
            $"entity-index/customer/{customerId}/",
            correlationId,
            maxAttempts: 30,
            delayMs: 2000);

        // Audit and entity-index are pointer records. Each must reference a correlation-bound archive blob
        // (archive/.../{correlationId}.jsonl) — assert the pointer's shape rather than one specific minute
        // bucket, since the referenced capture may sit in a different minute than the first archive blob.
        Assert.EndsWith("/payload-audit.jsonl", auditBlobName);
        AssertArchivePointer(auditContent, correlationId);
        Assert.EndsWith($"/{correlationId}.jsonl", entityIndexBlobName);
        AssertArchivePointer(entityIndexContent, correlationId);
        Assert.DoesNotContain($"{correlationId}@test.com", entityIndexContent);
    }

    private static void AssertArchivePointer(string content, string correlationId)
    {
        // Audit blobs are minute-window JSONL files shared across correlations (e.g. uncorrelated health
        // probes get auto-generated correlation ids and their own archive pointers). Inspect only the JSONL
        // row(s) belonging to this correlation, and assert at least one references a correlation-bound
        // archive blob (archive/.../{correlationId}.jsonl).
        const string marker = "\"archiveBlobName\":\"";
        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            if (!line.Contains(correlationId, StringComparison.Ordinal))
                continue;

            var start = line.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
                continue;

            start += marker.Length;
            var end = line.IndexOf('"', start);
            var archiveBlobName = line[start..end];
            if (archiveBlobName.StartsWith("archive/", StringComparison.Ordinal) &&
                archiveBlobName.EndsWith($"/{correlationId}.jsonl", StringComparison.Ordinal))
                return;
        }

        Assert.Fail($"Expected a row referencing a correlation-bound archive pointer (archive/.../{correlationId}.jsonl) in content: {content}");
    }

    private static async Task<(bool Found, string? ProcessedOnUtc)> PollForOutboxMessageAsync(
        string connectionString,
        string expectedType,
        Guid expectedOrderId,
        int maxAttempts,
        int delayMs)
    {
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                var result = await QueryOutboxForOrderAsync(connectionString, expectedType, expectedOrderId);
                if (result.Found && result.ProcessedOnUtc != null)
                    return result;
                // Row exists but not yet processed, or not yet created — keep polling
            }
            catch (Exception) when (attempt < maxAttempts)
            {
                // Connection not ready yet — retry
            }

            await Task.Delay(delayMs);
        }

        // Final check to distinguish "no row" from "row but not processed"
        try
        {
            return await QueryOutboxForOrderAsync(connectionString, expectedType, expectedOrderId);
        }
        catch
        {
            return (false, null);
        }
    }


    private static async Task<(string BlobName, string Content)> PollForBlobContentAsync(
        string storageConnectionString,
        string containerName,
        string prefix,
        string expectedCorrelationId,
        int maxAttempts,
        int delayMs,
        Func<string, bool>? contentPredicate = null)
    {
        var containerClient = new BlobServiceClient(storageConnectionString).GetBlobContainerClient(containerName);

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await foreach (var blob in containerClient.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, CancellationToken.None))
                {
                    var blobClient = containerClient.GetBlobClient(blob.Name);
                    var content = await blobClient.DownloadContentAsync();
                    var text = content.Value.Content.ToString();
                    if (text.Contains(expectedCorrelationId, StringComparison.Ordinal) &&
                        (contentPredicate == null || contentPredicate(text)))
                        return (blob.Name, text);
                }
            }
            catch (Exception) when (attempt < maxAttempts)
            {
                // Blob container or emulator may still be coming up.
            }

            await Task.Delay(delayMs);
        }

        throw new TimeoutException($"Blob prefix {prefix} did not contain correlation {expectedCorrelationId} after {maxAttempts} attempts.");
    }

    private static async Task<string> PollForBlobContentsAsync(
        string storageConnectionString,
        string containerName,
        string prefix,
        string expectedCorrelationId,
        int maxAttempts,
        int delayMs,
        Func<string, bool> contentPredicate)
    {
        var containerClient = new BlobServiceClient(storageConnectionString).GetBlobContainerClient(containerName);
        var lastMatchCount = 0;
        var lastCombinedText = string.Empty;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                var matchingContents = new List<string>();
                await foreach (var blob in containerClient.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, CancellationToken.None))
                {
                    var blobClient = containerClient.GetBlobClient(blob.Name);
                    var content = await blobClient.DownloadContentAsync();
                    var text = content.Value.Content.ToString();
                    if (text.Contains(expectedCorrelationId, StringComparison.Ordinal))
                        matchingContents.Add(text);
                }

                lastMatchCount = matchingContents.Count;
                lastCombinedText = string.Join(Environment.NewLine, matchingContents);
                if (lastMatchCount > 0 && contentPredicate(lastCombinedText))
                    return lastCombinedText;
            }
            catch (Exception) when (attempt < maxAttempts)
            {
                // Blob container or emulator may still be coming up.
            }

            await Task.Delay(delayMs);
        }

        throw new TimeoutException(
            $"Blob prefix {prefix} found {lastMatchCount} blob(s) with correlation {expectedCorrelationId}, but not the expected content after {maxAttempts} attempts. Last content: {lastCombinedText}");
    }

    private static async Task<(bool Found, string? ProcessedOnUtc)> QueryOutboxForOrderAsync(
        string connectionString,
        string expectedType,
        Guid expectedOrderId)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT type, processed_on_utc, payload
            FROM outbox_messages
            WHERE type = @Type
            ORDER BY occurred_on_utc DESC
            """;
        command.Parameters.AddWithValue("@Type", expectedType);

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var payload = reader.GetString(2);
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.TryGetProperty("OrderId", out var orderIdProp) &&
                orderIdProp.GetGuid() == expectedOrderId)
            {
                var processedOnUtc = await reader.IsDBNullAsync(1)
                    ? null
                    : (await reader.GetFieldValueAsync<DateTimeOffset>(1)).ToString("O");
                return (true, processedOnUtc);
            }
        }

        return (false, null);
    }

    private static async Task<HttpResponseMessage> PollForHealthyAsync(
        HttpClient client,
        string endpoint,
        int maxAttempts = 30,
        int delayMs = 2000)
    {
        HttpResponseMessage? lastResponse = null;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                lastResponse = await client.GetAsync(endpoint, cts.Token);
                if (lastResponse.IsSuccessStatusCode)
                    return lastResponse;
            }
            catch (Exception) when (attempt < maxAttempts)
            {
                // Connection refused, timeout, etc. — retry
            }

            await Task.Delay(delayMs);
        }

        return lastResponse ?? throw new TimeoutException(
            $"Health endpoint {endpoint} did not become healthy after {maxAttempts} attempts");
    }

    private static async Task EnsureSuccessWithBodyAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;

        var body = await response.Content.ReadAsStringAsync();
        Assert.Fail($"Expected success status code, got {(int)response.StatusCode} {response.StatusCode}. Body: {body}");
    }
}
