
namespace StarterApp.Tests.Application.Commands;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class UpdateOrderStatusCommandHandlerTests : PostgresCommandHandlerTestBase
{
    public UpdateOrderStatusCommandHandlerTests(ApiTestFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task Handle_ShouldUpdateStatusAndReturnDto()
    {
        // Arrange
        await using var context = CreateContext();

        var customer = TestEntities.Customer("Test Customer", Email.Create("test@example.com"));
        var product = TestEntities.Product("Product A", "Description", Money.Create(10m, "USD"), 10);
        context.Customers.Add(customer);
        context.Products.Add(product);
        await context.SaveChangesAsync();

        var order = TestEntities.Order(customer.Id);
        order.AddItem(product.Id, product.Name, 1, Money.Create(10m, "USD"), 0.1m);
        context.Orders.Add(order);
        await context.SaveChangesAsync();

        var handler = new UpdateOrderStatusCommandHandler(context, NullCacheInvalidator.Instance, TestOwnerOnlyPolicy.Instance, NullLogger<UpdateOrderStatusCommandHandler>.Instance);
        var command = new UpdateOrderStatusCommand { OrderId = order.Id, Status = OrderStatus.Confirmed };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        Assert.Equal("Confirmed", result.Status);
        Assert.Equal(order.Id, result.Id);
    }

    [Fact]
    public async Task Handle_ShouldPersistStatusChangedOutboxMessage()
    {
        // Arrange
        await using var context = CreateContext();

        var customer = TestEntities.Customer("Test Customer", Email.Create("test@example.com"));
        var product = TestEntities.Product("Product A", "Description", Money.Create(10m, "USD"), 10);
        context.Customers.Add(customer);
        context.Products.Add(product);
        await context.SaveChangesAsync();

        var order = TestEntities.Order(customer.Id);
        order.AddItem(product.Id, product.Name, 1, Money.Create(10m, "USD"), 0.1m);
        context.Orders.Add(order);
        await context.SaveChangesAsync();

        var handler = new UpdateOrderStatusCommandHandler(context, NullCacheInvalidator.Instance, TestOwnerOnlyPolicy.Instance, NullLogger<UpdateOrderStatusCommandHandler>.Instance);

        // Act
        await handler.HandleAsync(new UpdateOrderStatusCommand { OrderId = order.Id, Status = OrderStatus.Confirmed }, CancellationToken.None);

        // Assert
        var outboxMessage = await context.OutboxMessages
            .Where(message => message.Type == OrderStatusChangedDomainEvent.Contract)
            .SingleAsync();
        Assert.Equal(OrderStatusChangedDomainEvent.Contract, outboxMessage.Type);

        using var payload = JsonDocument.Parse(outboxMessage.Payload);
        Assert.Equal(order.Id, payload.RootElement.GetProperty("OrderId").GetGuid());
        Assert.Equal("Pending", payload.RootElement.GetProperty("PreviousStatus").GetString());
        Assert.Equal("Confirmed", payload.RootElement.GetProperty("NewStatus").GetString());
    }

    [Fact]
    public async Task SavingNewOrder_ShouldPersistOrderCreatedOutboxMessageWithoutHandlerOptIn()
    {
        // Arrange
        await using var context = CreateContext();

        var customer = TestEntities.Customer("Test Customer", Email.Create("test@example.com"));
        var product = TestEntities.Product("Product A", "Description", Money.Create(10m, "USD"), 10);
        context.Customers.Add(customer);
        context.Products.Add(product);
        await context.SaveChangesAsync();

        var order = TestEntities.Order(customer.Id);
        order.AddItem(product.Id, product.Name, 2, Money.Create(10m, "USD"), 0.1m);
        context.Orders.Add(order);

        // Act
        await context.SaveChangesAsync();

        // Assert
        var outboxMessage = await context.OutboxMessages
            .Where(message => message.Type == OrderCreatedDomainEvent.Contract)
            .SingleAsync();

        using var payload = JsonDocument.Parse(outboxMessage.Payload);
        Assert.Equal(order.Id, payload.RootElement.GetProperty("OrderId").GetGuid());
        Assert.Equal(1, payload.RootElement.GetProperty("LineItemCount").GetInt32());
        Assert.Equal(2, payload.RootElement.GetProperty("TotalQuantity").GetInt32());
    }

    [Fact]
    public async Task Handle_WithNonExistentOrder_ShouldThrowEntityNotFoundException()
    {
        // Arrange
        await using var context = CreateContext();

        var handler = new UpdateOrderStatusCommandHandler(context, NullCacheInvalidator.Instance, TestOwnerOnlyPolicy.Instance, NullLogger<UpdateOrderStatusCommandHandler>.Instance);
        var command = new UpdateOrderStatusCommand { OrderId = Guid.NewGuid(), Status = OrderStatus.Confirmed };

        // Act & Assert
        await Assert.ThrowsAsync<EntityNotFoundException>(() =>
            handler.HandleAsync(command, CancellationToken.None));
    }

    [Fact]
    public async Task Handle_WithInvalidTransition_ShouldThrowDomainRuleException()
    {
        // Arrange
        await using var context = CreateContext();

        var customer = TestEntities.Customer("Test Customer", Email.Create("test@example.com"));
        context.Customers.Add(customer);
        var product = TestEntities.Product("Product A", "Description", Money.Create(10m, "USD"), 10);
        context.Products.Add(product);
        await context.SaveChangesAsync();

        var order = TestEntities.Order(customer.Id);
        order.AddItem(product.Id, product.Name, 1, Money.Create(10m, "USD"), 0.1m);
        context.Orders.Add(order);
        await context.SaveChangesAsync();

        var handler = new UpdateOrderStatusCommandHandler(context, NullCacheInvalidator.Instance, TestOwnerOnlyPolicy.Instance, NullLogger<UpdateOrderStatusCommandHandler>.Instance);
        var command = new UpdateOrderStatusCommand { OrderId = order.Id, Status = OrderStatus.Delivered };

        // Act & Assert — Pending → Delivered is not a valid transition
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            handler.HandleAsync(command, CancellationToken.None));
    }

    [Fact]
    public async Task Handle_WhenCancelling_ShouldRestoreProductStock()
    {
        // Arrange
        await using var context = CreateContext();

        var customer = TestEntities.Customer("Test Customer", Email.Create("test@example.com"));
        var product = TestEntities.Product("Test Product", "Description", Money.Create(10.00m, "USD"), 100);
        context.Customers.Add(customer);
        context.Products.Add(product);
        await context.SaveChangesAsync();

        var createHandler = new CreateOrderCommandHandler(context, NullCacheInvalidator.Instance, TestOwnerOnlyPolicy.Instance, NullLogger<CreateOrderCommandHandler>.Instance, TimeProvider.System, new DoneBefore());
        var orderDto = await createHandler.HandleAsync(new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items = [new() { ProductId = product.Id, Quantity = 15 }]
        }, CancellationToken.None);

        var decrementedProduct = await context.Products.FindAsync(product.Id);
        Assert.Equal(85, decrementedProduct!.Stock);

        var handler = new UpdateOrderStatusCommandHandler(context, NullCacheInvalidator.Instance, TestOwnerOnlyPolicy.Instance, NullLogger<UpdateOrderStatusCommandHandler>.Instance);

        // Act
        var result = await handler.HandleAsync(
            new UpdateOrderStatusCommand { OrderId = orderDto.Id, Status = OrderStatus.Cancelled },
            CancellationToken.None);

        // Assert
        Assert.Equal("Cancelled", result.Status);

        var updatedProduct = await context.Products.FindAsync(product.Id);
        Assert.Equal(100, updatedProduct!.Stock);
    }
}
