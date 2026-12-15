namespace StarterApp.Tests.Integration;

// The xmin row-version token on Customer/Product/Order is convention-checked for configuration, but the
// runtime behaviour (a stale write actually failing) was previously untested. This exercises it
// against real PostgreSQL: two contexts load the same row, the first write wins, the second write
// carries a stale xmin and must surface DbUpdateConcurrencyException — which the API maps to 409.
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class OptimisticConcurrencyIntegrationTests : IAsyncLifetime
{
    private readonly ApiTestFixture _fixture;

    public OptimisticConcurrencyIntegrationTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async ValueTask InitializeAsync()
    {
        await _fixture.ResetDatabaseAsync();
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task ConcurrentProductWrites_StaleUpdate_ThrowsConcurrencyException()
    {
        var created = await _fixture.Client.PostAsJsonAsync("/api/v1/products", new CreateProductCommand
        {
            Name = "Concurrency Product",
            Description = "Row version conflict test",
            Price = 9.99m,
            Currency = "USD",
            Stock = 100
        });
        created.EnsureSuccessStatusCode();
        var product = await created.Content.ReadFromJsonAsync<ProductDto>();
        Assert.NotNull(product);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_fixture.ConnectionString)
            .AddInterceptors(new DomainEventsInterceptor(TimeProvider.System))
            .Options;

        await using var firstContext = new ApplicationDbContext(options);
        await using var secondContext = new ApplicationDbContext(options);

        var firstView = await firstContext.Products.SingleAsync(p => p.Id == product.Id);
        var secondView = await secondContext.Products.SingleAsync(p => p.Id == product.Id);

        // First writer wins and advances the row's xmin.
        firstView.UpdateStock(-5);
        await firstContext.SaveChangesAsync();

        // Second writer still holds the original xmin — its UPDATE matches zero rows.
        secondView.UpdateStock(-10);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondContext.SaveChangesAsync());
    }

    [Fact]
    public async Task ConcurrentCustomerWrites_StaleUpdate_ThrowsConcurrencyException()
    {
        var created = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", new CreateCustomerCommand
        {
            Name = "Concurrency Customer",
            Email = "concurrency@example.com"
        });
        created.EnsureSuccessStatusCode();
        var customer = await created.Content.ReadFromJsonAsync<CustomerDto>();
        Assert.NotNull(customer);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_fixture.ConnectionString)
            .AddInterceptors(new DomainEventsInterceptor(TimeProvider.System))
            .Options;

        await using var firstContext = new ApplicationDbContext(options);
        await using var secondContext = new ApplicationDbContext(options);

        var firstView = await firstContext.Customers.SingleAsync(c => c.Id == customer.Id);
        var secondView = await secondContext.Customers.SingleAsync(c => c.Id == customer.Id);

        firstView.UpdateDetails("First Writer", Email.Create("first@example.com"));
        await firstContext.SaveChangesAsync();

        secondView.UpdateDetails("Second Writer", Email.Create("second@example.com"));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondContext.SaveChangesAsync());
    }

    // Each writer changes only order_items rows; without a write to the order's own row its xmin would not move and both would pass.
    [Theory]
    [InlineData("add", "add")]
    [InlineData("add", "remove")]
    [InlineData("remove", "add")]
    public async Task ConcurrentChangesToOneOrdersItems_TheSecond_ThrowsConcurrencyException(string firstChange, string secondChange)
    {
        var customer = await CreatedAsync<CustomerDto>("/api/v1/customers", new CreateCustomerCommand { Name = "Buyer", Email = "buyer@example.com" });
        var ordered = await CreatedAsync<ProductDto>("/api/v1/products", NewProduct("Ordered"));
        var other = await CreatedAsync<ProductDto>("/api/v1/products", NewProduct("Other"));
        var another = await CreatedAsync<ProductDto>("/api/v1/products", NewProduct("Another"));
        var order = await CreatedAsync<OrderDto>("/api/v1/orders", new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items = [new CreateOrderItemCommand { ProductId = ordered.Id, Quantity = 1 }],
        });

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_fixture.ConnectionString)
            .AddInterceptors(new DomainEventsInterceptor(TimeProvider.System))
            .Options;
        await using var firstContext = new ApplicationDbContext(options);
        await using var secondContext = new ApplicationDbContext(options);
        var firstView = await firstContext.Orders.Include(o => o.Items).SingleAsync(o => o.Id == order.Id);
        var secondView = await secondContext.Orders.Include(o => o.Items).SingleAsync(o => o.Id == order.Id);

        Change(firstView, firstChange, other);
        await firstContext.SaveChangesAsync();

        Change(secondView, secondChange, another);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondContext.SaveChangesAsync());

        void Change(Order view, string change, ProductDto added)
        {
            if (change == "add")
                view.AddItem(added.Id, added.Name, 1, Money.Create(1m, "USD"));
            else
                view.RemoveItem(ordered.Id);
        }
    }

    [Fact]
    public async Task AnOrderWhoseItemsDidNotChange_IsNotWritten()
    {
        var customer = await CreatedAsync<CustomerDto>("/api/v1/customers", new CreateCustomerCommand { Name = "Buyer", Email = "buyer@example.com" });
        var ordered = await CreatedAsync<ProductDto>("/api/v1/products", NewProduct("Ordered"));
        var order = await CreatedAsync<OrderDto>("/api/v1/orders", new CreateOrderCommand
        {
            CustomerId = customer.Id,
            Items = [new CreateOrderItemCommand { ProductId = ordered.Id, Quantity = 1 }],
        });

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_fixture.ConnectionString)
            .AddInterceptors(new DomainEventsInterceptor(TimeProvider.System))
            .Options;
        await using var context = new ApplicationDbContext(options);
        var view = await context.Orders.Include(o => o.Items).SingleAsync(o => o.Id == order.Id);
        var product = await context.Products.SingleAsync(p => p.Id == ordered.Id);
        var before = (view.RowVersion, view.LastUpdated);

        product.UpdateStock(1);
        await context.SaveChangesAsync();

        await context.Entry(view).ReloadAsync();
        Assert.Equal(before, (view.RowVersion, view.LastUpdated));
    }

    private static CreateProductCommand NewProduct(string name) =>
        new() { Name = name, Description = "Order item concurrency test", Price = 1m, Currency = "USD", Stock = 10 };

    private async Task<T> CreatedAsync<T>(string path, object body)
    {
        var response = await _fixture.Client.PostAsJsonAsync(path, body);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
