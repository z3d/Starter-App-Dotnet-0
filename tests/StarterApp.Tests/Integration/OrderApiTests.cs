namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class OrderApiTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions EnumsByName = new(JsonSerializerOptions.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private readonly ApiTestFixture _fixture;
    private readonly ITestOutputHelper _output;

    public OrderApiTests(ApiTestFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    public async ValueTask InitializeAsync()
    {
        try
        {
            _output.WriteLine("Resetting database for order test");
            await _fixture.ResetDatabaseAsync();
            _output.WriteLine("Database reset complete");
        }
        catch (Exception ex)
        {
            _output.WriteLine($"Error during database reset: {ex.GetType().Name}");
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            _output.WriteLine($"Warning: Cleanup error: {ex.Message}");
        }
    }

    private async Task<(CustomerDto customer, ProductDto product)> CreateTestData()
    {
        // Create customer
        var customerCommand = new CreateCustomerCommand { Name = "Test Customer", Email = "test@example.com" };
        var customerResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", customerCommand);
        customerResponse.EnsureSuccessStatusCode();
        var customer = await customerResponse.Content.ReadFromJsonAsync<CustomerDto>();
        Assert.NotNull(customer);

        // Create product
        var productCommand = new CreateProductCommand
        {
            Name = "Test Product",
            Description = "A test product for order testing",
            Price = 19.99m,
            Currency = "USD",
            Stock = 100
        };
        var productResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/products", productCommand);
        productResponse.EnsureSuccessStatusCode();
        var product = await productResponse.Content.ReadFromJsonAsync<ProductDto>();
        Assert.NotNull(product);

        return (customer, product);
    }

    private async Task MoveOrderToDeliveredAsync(Guid orderId)
    {
        await UpdateOrderStatusAndAssertAsync(orderId, OrderStatus.Confirmed);
        await UpdateOrderStatusAndAssertAsync(orderId, OrderStatus.Processing);
        await UpdateOrderStatusAndAssertAsync(orderId, OrderStatus.Shipped);
        await UpdateOrderStatusAndAssertAsync(orderId, OrderStatus.Delivered);
    }

    private async Task UpdateOrderStatusAndAssertAsync(Guid orderId, OrderStatus status)
    {
        var response = await _fixture.Client.PutAsJsonAsync($"/api/v1/orders/{orderId}/status",
            new UpdateOrderStatusCommand { OrderId = orderId, Status = status }, EnumsByName);

        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync();
            _output.WriteLine($"Expected transition to {status} but got: {response.StatusCode}");
            _output.WriteLine($"Error response: {errorContent}");
        }

        response.EnsureSuccessStatusCode();

        var updatedOrder = await response.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(updatedOrder);
        Assert.Equal(status.ToString(), updatedOrder.Status);
    }

    [Fact]
    public async Task GetOrdersByCustomer_WithIdenticalOrderDates_ShouldPageWithoutDuplicatesOrGaps()
    {
        var (customer, product) = await CreateTestData();

        var createdIds = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            var createResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", new CreateOrderCommand
            {
                CustomerId = customer.Id,
                Items = [new CreateOrderItemCommand { ProductId = product.Id, Quantity = 1 }]
            });
            createResponse.EnsureSuccessStatusCode();
            var order = await createResponse.Content.ReadFromJsonAsync<OrderDto>();
            Assert.NotNull(order);
            createdIds.Add(order.Id);
        }

        // Force every order to share one order_date so OFFSET pagination must rely on the id tie-breaker;
        // without it, rows in the same-timestamp tie group can duplicate across pages or be skipped.
        await using (var connection = new NpgsqlConnection(_fixture.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "UPDATE orders SET order_date = @date WHERE customer_id = @customerId", connection);
            command.Parameters.AddWithValue("date", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
            command.Parameters.AddWithValue("customerId", customer.Id);
            await command.ExecuteNonQueryAsync();
        }

        var pagedIds = new List<Guid>();
        var page = 1;
        while (true)
        {
            var listResponse = await _fixture.Client.GetAsync($"/api/v1/orders/customer/{customer.Id}?page={page}&pageSize=2");
            listResponse.EnsureSuccessStatusCode();
            var paged = await listResponse.Content.ReadFromJsonAsync<PagedResponse<OrderReadModel>>();
            Assert.NotNull(paged);
            pagedIds.AddRange(paged.Data.Select(order => order.Id));
            if (!paged.HasMore)
                break;
            page++;
        }

        Assert.Equal(createdIds.Count, pagedIds.Distinct().Count());
        Assert.Equal(createdIds.OrderBy(id => id), pagedIds.OrderBy(id => id));
    }

    [Fact]
    public async Task GetOrder_WithNonExistentId_ShouldReturnNotFound()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();

        // Act
        var response = await _fixture.Client.GetAsync($"/api/v1/orders/{nonExistentId}");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetOrder_WithValidId_ShouldReturnOrder()
    {
        // Arrange - Create test data
        var (customer, product) = await CreateTestData();

        // Create order
        var orderCommand = OrderCommands.SimpleOrder(customer.Id, product.Id);
        var createResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);
        createResponse.EnsureSuccessStatusCode();
        var createdOrder = await createResponse.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);

        _output.WriteLine($"Created order with ID: {createdOrder.Id}");

        // Act
        var response = await _fixture.Client.GetAsync($"/api/v1/orders/{createdOrder.Id}");

        // Debug: Log the response details if it fails
        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync();
            _output.WriteLine($"GET order failed with status: {response.StatusCode}");
            _output.WriteLine($"Error response: {errorContent}");
        }

        // Assert
        response.EnsureSuccessStatusCode();
        var retrievedOrder = await response.Content.ReadFromJsonAsync<OrderDto>();

        Assert.NotNull(retrievedOrder);
        Assert.Equal(createdOrder.Id, retrievedOrder.Id);
        Assert.Equal(customer.Id, retrievedOrder.CustomerId);
        Assert.Equal(OrderStatus.Pending.ToString(), retrievedOrder.Status);
        Assert.Single(retrievedOrder.Items);
    }



    [Fact]
    public async Task GetOrdersByCustomer_WithNonExistentCustomer_ShouldReturnEmptyList()
    {
        // Arrange
        var nonExistentCustomerId = 999999;

        // Act
        var response = await _fixture.Client.GetAsync($"/api/v1/orders/customer/{nonExistentCustomerId}");

        // Assert
        response.EnsureSuccessStatusCode();
        var pagedResult = await response.Content.ReadFromJsonAsync<PagedResponse<OrderReadModel>>();
        Assert.NotNull(pagedResult);
        Assert.Empty(pagedResult.Data);
    }

    [Fact]
    public async Task GetOrdersByCustomer_WithValidCustomer_ShouldReturnOrders()
    {
        // Arrange - Create test data
        var (customer, product) = await CreateTestData();

        // Create multiple orders for the customer
        var order1 = OrderCommands.SimpleOrder(customer.Id, product.Id);
        var order2 = OrderCommands.SimpleOrder(customer.Id, product.Id);

        await _fixture.Client.PostAsJsonAsync("/api/v1/orders", order1);
        await _fixture.Client.PostAsJsonAsync("/api/v1/orders", order2);

        // Act
        var response = await _fixture.Client.GetAsync($"/api/v1/orders/customer/{customer.Id}");

        // Assert
        response.EnsureSuccessStatusCode();
        var pagedResult = await response.Content.ReadFromJsonAsync<PagedResponse<OrderReadModel>>();
        Assert.NotNull(pagedResult);
        Assert.Equal(2, pagedResult.Data.Count);
        Assert.All(pagedResult.Data, order => Assert.Equal(customer.Id, order.CustomerId));
    }

    [Fact]
    public async Task GetOrdersByStatus_WithValidStatus_ShouldReturnMatchingOrders()
    {
        // Arrange - Create test data
        var (customer, product) = await CreateTestData();

        // Create order
        var orderCommand = OrderCommands.SimpleOrder(customer.Id, product.Id);
        await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);

        // Act
        var response = await _fixture.Client.GetAsync("/api/v1/orders/status/Pending");

        // Assert
        response.EnsureSuccessStatusCode();
        var pagedResult = await response.Content.ReadFromJsonAsync<PagedResponse<OrderReadModel>>();
        Assert.NotNull(pagedResult);
        Assert.True(pagedResult.Data.Count >= 1);
        Assert.All(pagedResult.Data, order => Assert.Equal("Pending", order.Status));
    }

    [Fact]
    public async Task GetOrdersByStatus_WithNonExistentStatus_ShouldReturnBadRequest()
    {
        // Act
        var response = await _fixture.Client.GetAsync("/api/v1/orders/status/NonExistentStatus");

        // Assert - Invalid status is rejected by validation
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_WithValidData_ShouldCreateOrder()
    {
        // Arrange - Create test data
        var (customer, product) = await CreateTestData();

        var orderCommand = new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items = [new CreateOrderItemCommand { ProductId = product.Id, Quantity = 2 }]
        };

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);

        // Assert
        response.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var createdOrder = await response.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);
        Assert.NotEqual(Guid.Empty, createdOrder.Id);
        Assert.Equal(customer.Id, createdOrder.CustomerId);
        Assert.Equal(OrderStatus.Pending.ToString(), createdOrder.Status);
        Assert.Single(createdOrder.Items);

        var orderItem = createdOrder.Items.First();
        Assert.Equal(2, orderItem.Quantity);
        Assert.Equal(19.99m, orderItem.UnitPriceExcludingGst);
    }

    [Fact]
    public async Task CreateOrder_WithNonExistentCustomer_ShouldReturnNotFound()
    {
        // Arrange - Need to create a product first since order creation validates products exist
        var productCommand = new CreateProductCommand
        {
            Name = "Test Product",
            Description = "A test product",
            Price = 19.99m,
            Currency = "USD",
            Stock = 100
        };
        var productResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/products", productCommand);
        productResponse.EnsureSuccessStatusCode();
        var product = await productResponse.Content.ReadFromJsonAsync<ProductDto>();
        Assert.NotNull(product);

        var orderCommand = OrderCommands.SimpleOrder(999999, product.Id); // Non-existent customer

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);

        // Debug: Log the response details
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            var errorContent = await response.Content.ReadAsStringAsync();
            _output.WriteLine($"Expected NotFound but got: {response.StatusCode}");
            _output.WriteLine($"Error response: {errorContent}");
        }

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_WithMultipleItems_ShouldCreateOrderWithAllItems()
    {
        // Arrange - Create test data
        var (customer, product) = await CreateTestData();

        // Create second product
        var product2Command = new CreateProductCommand
        {
            Name = "Test Product 2",
            Description = "Second test product",
            Price = 25.00m,
            Currency = "USD",
            Stock = 50
        };
        var product2Response = await _fixture.Client.PostAsJsonAsync("/api/v1/products", product2Command);
        product2Response.EnsureSuccessStatusCode();
        var product2 = await product2Response.Content.ReadFromJsonAsync<ProductDto>();
        Assert.NotNull(product2);

        var orderCommand = OrderCommands.MultipleItemsOrder(customer.Id, product.Id, product2.Id);

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);

        // Assert
        response.EnsureSuccessStatusCode();
        var createdOrder = await response.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);
        Assert.Equal(2, createdOrder.Items.Count);

        var item1 = createdOrder.Items.FirstOrDefault(i => i.Quantity == 1);
        Assert.NotNull(item1);
        Assert.Equal(product.Price, item1.UnitPriceExcludingGst);

        var item2 = createdOrder.Items.FirstOrDefault(i => i.Quantity == 3);
        Assert.NotNull(item2);
        Assert.Equal(product2.Price, item2.UnitPriceExcludingGst);
    }

    [Fact]
    public async Task UpdateOrderStatus_WithValidData_ShouldUpdateStatus()
    {
        // Arrange - Create test data and order
        var (customer, product) = await CreateTestData();

        var orderCommand = OrderCommands.SimpleOrder(customer.Id, product.Id);
        var createResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);
        createResponse.EnsureSuccessStatusCode();
        var createdOrder = await createResponse.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);

        var updateCommand = new UpdateOrderStatusCommand
        {
            OrderId = createdOrder.Id,
            Status = OrderStatus.Confirmed
        };

        // Act
        var response = await _fixture.Client.PutAsJsonAsync($"/api/v1/orders/{createdOrder.Id}/status", updateCommand, EnumsByName);

        // Debug: Log the response details if it fails
        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync();
            _output.WriteLine($"Update order status failed with status: {response.StatusCode}");
            _output.WriteLine($"Error response: {errorContent}");
            _output.WriteLine($"Update command: {System.Text.Json.JsonSerializer.Serialize(updateCommand)}");
            _output.WriteLine($"URL: /api/orders/{createdOrder.Id}/status");
        }

        // Assert
        response.EnsureSuccessStatusCode();
        var updatedOrder = await response.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(updatedOrder);
        Assert.Equal(OrderStatus.Confirmed.ToString(), updatedOrder.Status);
    }

    [Fact]
    public async Task UpdateOrderStatus_WithNonExistentOrder_ShouldReturnNotFound()
    {
        // Arrange
        var nonExistentOrderId = Guid.NewGuid();
        var updateCommand = new UpdateOrderStatusCommand
        {
            OrderId = nonExistentOrderId,
            Status = OrderStatus.Processing
        };

        // Act
        var response = await _fixture.Client.PutAsJsonAsync($"/api/v1/orders/{nonExistentOrderId}/status", updateCommand, EnumsByName);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateOrderStatus_WithMismatchedIds_ShouldReturnBadRequest()
    {
        // Arrange
        var bodyId = Guid.NewGuid();
        var urlId = Guid.NewGuid();
        var updateCommand = new UpdateOrderStatusCommand
        {
            OrderId = bodyId,
            Status = OrderStatus.Processing
        };

        // Act - URL ID doesn't match command ID
        var response = await _fixture.Client.PutAsJsonAsync($"/api/v1/orders/{urlId}/status", updateCommand, EnumsByName);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CancelOrder_WithValidOrder_ShouldCancelOrder()
    {
        // Arrange - Create test data and order
        var (customer, product) = await CreateTestData();

        var orderCommand = OrderCommands.SimpleOrder(customer.Id, product.Id);
        var createResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);
        createResponse.EnsureSuccessStatusCode();
        var createdOrder = await createResponse.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);

        // Act
        var response = await _fixture.Client.PostAsync($"/api/v1/orders/{createdOrder.Id}/cancel", null);

        // Debug: Log the response details if it fails
        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync();
            _output.WriteLine($"Cancel order failed with status: {response.StatusCode}");
            _output.WriteLine($"Error response: {errorContent}");
            _output.WriteLine($"URL: /api/orders/{createdOrder.Id}/cancel");
        }

        // Assert
        response.EnsureSuccessStatusCode();
        var cancelledOrder = await response.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(cancelledOrder);
        Assert.Equal(OrderStatus.Cancelled.ToString(), cancelledOrder.Status);
    }

    [Fact]
    public async Task CancelOrder_WithNonExistentOrder_ShouldReturnNotFound()
    {
        // Arrange
        var nonExistentOrderId = Guid.NewGuid();

        // Act
        var response = await _fixture.Client.PostAsync($"/api/v1/orders/{nonExistentOrderId}/cancel", null);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_WithNonExistentProduct_ShouldReturnNotFound()
    {
        // Arrange - Create customer but use non-existent product
        var customerCommand = new CreateCustomerCommand { Name = "Test Customer", Email = "test@example.com" };
        var customerResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", customerCommand);
        customerResponse.EnsureSuccessStatusCode();
        var customer = await customerResponse.Content.ReadFromJsonAsync<CustomerDto>();
        Assert.NotNull(customer);

        var orderCommand = OrderCommands.SimpleOrder(customer.Id, 999999); // Non-existent product

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);

        // Debug: Log the response details
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            var errorContent = await response.Content.ReadAsStringAsync();
            _output.WriteLine($"Expected NotFound but got: {response.StatusCode}");
            _output.WriteLine($"Error response: {errorContent}");
        }

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_WithEmptyItems_ShouldReturnBadRequest()
    {
        // Arrange - Create customer
        var customerCommand = new CreateCustomerCommand { Name = "Test Customer", Email = "test@example.com" };
        var customerResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", customerCommand);
        customerResponse.EnsureSuccessStatusCode();
        var customer = await customerResponse.Content.ReadFromJsonAsync<CustomerDto>();
        Assert.NotNull(customer);

        var orderCommand = new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items = [] // No items added - validation rejects this
        };

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);

        // Assert - Orders must have at least one item
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_WithMoreThanMaxItems_ShouldReturnBadRequest()
    {
        var customerCommand = new CreateCustomerCommand { Name = "Test Customer", Email = "test@example.com" };
        var customerResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", customerCommand);
        customerResponse.EnsureSuccessStatusCode();
        var customer = await customerResponse.Content.ReadFromJsonAsync<CustomerDto>();
        Assert.NotNull(customer);

        var orderCommand = new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items = Enumerable.Range(1, 51)
                .Select(productId => new CreateOrderItemCommand
                {
                    ProductId = productId,
                    Quantity = 1
                })
                .ToList()
        };

        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problemDetails);
        Assert.Equal(400, problemDetails.Status);
        Assert.Equal("Bad Request", problemDetails.Title);
    }

    [Fact]
    public async Task CreateOrder_WithNegativeQuantity_ShouldReturnBadRequest()
    {
        // Arrange - Create test data
        var (customer, product) = await CreateTestData();

        var orderCommand = new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items = [new CreateOrderItemCommand { ProductId = product.Id, Quantity = -1 }] // Negative quantity
        };

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);

        // Debug: Log the response details
        if (response.StatusCode != HttpStatusCode.BadRequest)
        {
            var errorContent = await response.Content.ReadAsStringAsync();
            _output.WriteLine($"Expected BadRequest but got: {response.StatusCode}");
            _output.WriteLine($"Error response: {errorContent}");
        }

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_WithDuplicateProductIds_ShouldReturnBadRequest()
    {
        // Arrange
        var (customer, product) = await CreateTestData();

        var orderCommand = new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items =
            [
                new CreateOrderItemCommand { ProductId = product.Id, Quantity = 1 },
                new CreateOrderItemCommand { ProductId = product.Id, Quantity = 2 }
            ]
        };

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdateOrderStatus_WithInvalidStatus_ShouldReturnBadRequest()
    {
        // Arrange - Create test data and order
        var (customer, product) = await CreateTestData();

        var orderCommand = OrderCommands.SimpleOrder(customer.Id, product.Id);
        var createResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);
        createResponse.EnsureSuccessStatusCode();
        var createdOrder = await createResponse.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);

        var updateCommand = new
        {
            orderId = createdOrder.Id,
            status = "InvalidStatus"
        };

        // Act
        var response = await _fixture.Client.PutAsJsonAsync($"/api/v1/orders/{createdOrder.Id}/status", updateCommand);

        // Debug: Log the response details
        if (response.StatusCode != HttpStatusCode.BadRequest)
        {
            var errorContent = await response.Content.ReadAsStringAsync();
            _output.WriteLine($"Expected BadRequest but got: {response.StatusCode}");
            _output.WriteLine($"Error response: {errorContent}");
        }

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdateOrderStatus_WithLowercaseStatus_ShouldSucceed()
    {
        var (customer, product) = await CreateTestData();

        var orderCommand = OrderCommands.SimpleOrder(customer.Id, product.Id);
        var createResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);
        createResponse.EnsureSuccessStatusCode();
        var createdOrder = await createResponse.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);

        var response = await _fixture.Client.PutAsJsonAsync(
            $"/api/v1/orders/{createdOrder.Id}/status",
            new
            {
                orderId = createdOrder.Id,
                status = "confirmed"
            });

        response.EnsureSuccessStatusCode();

        var updatedOrder = await response.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(updatedOrder);
        Assert.Equal(OrderStatus.Confirmed.ToString(), updatedOrder.Status);
    }

    [Fact]
    public async Task UpdateOrderStatus_WithInvalidTransition_ShouldReturnConflict()
    {
        // Arrange - Create test data and order, then update to Delivered
        var (customer, product) = await CreateTestData();

        var orderCommand = OrderCommands.SimpleOrder(customer.Id, product.Id);
        var createResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);
        createResponse.EnsureSuccessStatusCode();
        var createdOrder = await createResponse.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);

        await MoveOrderToDeliveredAsync(createdOrder.Id);

        // Now try to change from Delivered to Pending (invalid transition)
        var invalidUpdateCommand = new UpdateOrderStatusCommand
        {
            OrderId = createdOrder.Id,
            Status = OrderStatus.Pending
        };

        // Act
        var response = await _fixture.Client.PutAsJsonAsync($"/api/v1/orders/{createdOrder.Id}/status", invalidUpdateCommand, EnumsByName);

        // Assert — business rule violation returns 409 Conflict via global exception handler
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CancelOrder_WhenOrderIsDelivered_ShouldReturnConflict()
    {
        // Arrange - Create test data and order, then move to Delivered
        var (customer, product) = await CreateTestData();

        var orderCommand = OrderCommands.SimpleOrder(customer.Id, product.Id);
        var createResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);
        createResponse.EnsureSuccessStatusCode();
        var createdOrder = await createResponse.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);

        await MoveOrderToDeliveredAsync(createdOrder.Id);

        // Act
        var response = await _fixture.Client.PostAsync($"/api/v1/orders/{createdOrder.Id}/cancel", null);

        // Assert — business rule violation returns 409 Conflict via global exception handler
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_ShouldCalculateCorrectTotals()
    {
        // Arrange - Create test data
        var (customer, product) = await CreateTestData();

        var orderCommand = new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items = [new CreateOrderItemCommand { ProductId = product.Id, Quantity = 2 }]
        };

        // Act
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);

        // Assert
        response.EnsureSuccessStatusCode();
        var createdOrder = await response.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);

        var item = createdOrder.Items.Single();
        Assert.Equal(2, item.Quantity);
        Assert.Equal(product.Price, item.UnitPriceExcludingGst);
        Assert.Equal(OrderItem.DefaultGstRate, item.GstRate);

        // GST is computed per unit, rounded to whole cents (review finding #76), then x quantity —
        // so 19.99 * 0.10 = 1.999 rounds to 2.00 per unit, not 3.998 at the line total.
        var unitGst = decimal.Round(product.Price * OrderItem.DefaultGstRate, 2, MidpointRounding.AwayFromZero);
        var expectedTotalExcludingGst = product.Price * item.Quantity;
        var expectedTotalGstAmount = unitGst * item.Quantity;
        var expectedTotalIncludingGst = expectedTotalExcludingGst + expectedTotalGstAmount;

        // Verify calculations use catalog pricing and server-side GST
        Assert.Equal(expectedTotalExcludingGst, item.TotalPriceExcludingGst);
        Assert.Equal(expectedTotalIncludingGst, item.TotalPriceIncludingGst);

        // Check order-level totals
        Assert.Equal(expectedTotalExcludingGst, createdOrder.TotalExcludingGst);
        Assert.Equal(expectedTotalIncludingGst, createdOrder.TotalIncludingGst);
        Assert.Equal(expectedTotalGstAmount, createdOrder.TotalGstAmount);
    }

    [Fact]
    public async Task GetOrder_ShouldReturnCorrectTotals()
    {
        // Arrange - Create test data
        var (customer, product) = await CreateTestData();

        var orderCommand = new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items = [new CreateOrderItemCommand { ProductId = product.Id, Quantity = 2 }]
        };

        var createResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);
        createResponse.EnsureSuccessStatusCode();
        var createdOrder = await createResponse.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);

        // Act - GET the same order back via the Dapper read path
        var getResponse = await _fixture.Client.GetAsync($"/api/v1/orders/{createdOrder.Id}");
        getResponse.EnsureSuccessStatusCode();
        var retrievedOrder = await getResponse.Content.ReadFromJsonAsync<OrderDto>();

        // Assert - Read path totals must match write path totals
        Assert.NotNull(retrievedOrder);
        // GST is computed per unit, rounded to whole cents (review finding #76), then x quantity.
        var unitGst = decimal.Round(product.Price * OrderItem.DefaultGstRate, 2, MidpointRounding.AwayFromZero);
        var expectedTotalExcludingGst = product.Price * 2;
        var expectedTotalGstAmount = unitGst * 2;
        var expectedTotalIncludingGst = expectedTotalExcludingGst + expectedTotalGstAmount;

        Assert.Equal(expectedTotalExcludingGst, retrievedOrder.TotalExcludingGst);
        Assert.Equal(expectedTotalIncludingGst, retrievedOrder.TotalIncludingGst);
        Assert.Equal(expectedTotalGstAmount, retrievedOrder.TotalGstAmount);
    }

    [Fact]
    public async Task CreateOrder_WithSecondProductNotFound_ShouldNotLeavePartialOrder()
    {
        // Arrange - Create test data with one valid product
        var (customer, product) = await CreateTestData();

        var orderCommand = new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items =
            [
                new CreateOrderItemCommand { ProductId = product.Id, Quantity = 1 },   // Valid product
                new CreateOrderItemCommand { ProductId = 999999, Quantity = 1 }         // Non-existent product
            ]
        };

        // Act - This should fail on the second item
        var response = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        // Assert - No orphaned order should exist; customer's orders should be empty
        var ordersResponse = await _fixture.Client.GetAsync($"/api/v1/orders/customer/{customer.Id}");
        ordersResponse.EnsureSuccessStatusCode();
        var pagedResult = await ordersResponse.Content.ReadFromJsonAsync<PagedResponse<OrderReadModel>>();
        Assert.NotNull(pagedResult);
        Assert.Empty(pagedResult.Data);
    }

    [Fact]
    public async Task GetOrder_ShouldIncludeCorrectTimestamps()
    {
        // Arrange - Create test data
        var (customer, product) = await CreateTestData();
        var startTime = DateTimeOffset.UtcNow;

        // Create order
        var orderCommand = OrderCommands.SimpleOrder(customer.Id, product.Id);
        var createResponse = await _fixture.Client.PostAsJsonAsync("/api/v1/orders", orderCommand);
        createResponse.EnsureSuccessStatusCode();
        var createdOrder = await createResponse.Content.ReadFromJsonAsync<OrderDto>();
        Assert.NotNull(createdOrder);

        var endTime = DateTimeOffset.UtcNow;

        // Act
        var response = await _fixture.Client.GetAsync($"/api/v1/orders/{createdOrder.Id}");

        // Assert
        response.EnsureSuccessStatusCode();
        var retrievedOrder = await response.Content.ReadFromJsonAsync<OrderDto>();

        Assert.NotNull(retrievedOrder);
        Assert.True(retrievedOrder.OrderDate >= startTime);
        Assert.True(retrievedOrder.OrderDate <= endTime);
        Assert.True(retrievedOrder.LastUpdated >= startTime);
        Assert.True(retrievedOrder.LastUpdated <= endTime);
    }
}
