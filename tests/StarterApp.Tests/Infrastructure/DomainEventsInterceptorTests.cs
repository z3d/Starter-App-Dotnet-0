namespace StarterApp.Tests.Infrastructure;

// The domain reads no clock. This is the one place a timestamp enters a saved row, so it pins
// the contract: one instant per SaveChanges lands on the audit columns and on every event.
public class DomainEventsInterceptorTests
{
    private static readonly DateTimeOffset First = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly DateTimeOffset Second = First.AddHours(6);

    private static ApplicationDbContext CreateDbContext(string databaseName, TimeProvider clock)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .AddInterceptors(new DomainEventsInterceptor(clock))
            .Options;
        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task SaveChanges_StampsAuditColumnsAndEventTimeFromOneClockRead()
    {
        var dbName = Guid.NewGuid().ToString();
        var clock = new SettableTimeProvider(First);

        var product = TestEntities.Product();
        var order = TestEntities.Order(customerId: 42);
        order.AddItem(7, product.Name, 1, product.Price);

        await using (var context = CreateDbContext(dbName, clock))
        {
            context.Products.Add(product);
            context.Orders.Add(order);
            await context.SaveChangesAsync();
        }

        Assert.Equal(First, product.DateCreated);
        Assert.Equal(First, product.LastUpdated);
        Assert.Equal(First, order.DateCreated);
        Assert.Equal(First, order.LastUpdated);

        await using (var context = CreateDbContext(dbName, clock))
        {
            var created = Assert.Single(await context.OutboxMessages.ToListAsync());
            Assert.Equal(OrderCreatedDomainEvent.Contract, created.Type);
            Assert.Equal(First, created.OccurredOnUtc);
        }

        clock.UtcNow = Second;

        await using (var context = CreateDbContext(dbName, clock))
        {
            var tracked = await context.Orders.Include(o => o.Items).SingleAsync();
            tracked.UpdateStatus(OrderStatus.Confirmed);
            await context.SaveChangesAsync();

            Assert.Equal(First, tracked.DateCreated);
            Assert.Equal(Second, tracked.LastUpdated);

            var statusChanged = Assert.Single(
                await context.OutboxMessages.Where(m => m.Type == OrderStatusChangedDomainEvent.Contract).ToListAsync());
            Assert.Equal(Second, statusChanged.OccurredOnUtc);
            Assert.Contains($"\"LastUpdated\":\"{Second:yyyy-MM-dd'T'HH:mm:ss}", statusChanged.Payload);
        }
    }

    [Theory]
    [InlineData("add a line")]
    [InlineData("remove a line")]
    [InlineData("change a line")]
    [InlineData("replace a value a line owns")]
    public async Task AChangeToAChildRowAlone_WritesItsAggregatesRow_AndNoOtherAggregates(string change)
    {
        var dbName = Guid.NewGuid().ToString();
        var clock = new SettableTimeProvider(First);
        Guid changedId, untouchedId;
        await using (var context = new BasketContext(dbName, clock))
        {
            var changed = new Basket();
            var untouched = new Basket();
            changed.Add("first", 1m);
            changed.Add("second", 2m);
            untouched.Add("first", 1m);
            context.AddRange(changed, untouched);
            await context.SaveChangesAsync();
            (changedId, untouchedId) = (changed.Id, untouched.Id);
        }

        clock.UtcNow = Second;
        await using (var context = new BasketContext(dbName, clock))
        {
            var baskets = await context.Baskets.Include(basket => basket.Lines).ToListAsync();
            var basket = baskets.Single(candidate => candidate.Id == changedId);
            if (change == "add a line")
                basket.Add("third", 3m);
            else if (change == "remove a line")
                basket.Remove("first");
            else if (change == "change a line")
                basket.Lines[0].Rename("renamed");
            else
                basket.Lines[0].Reprice(9m);

            await context.SaveChangesAsync();

            Assert.Equal(Second, basket.LastUpdated);
            Assert.Equal(First, baskets.Single(candidate => candidate.Id == untouchedId).LastUpdated);
        }
    }

    private sealed class Basket : AggregateRoot
    {
        private readonly List<BasketLine> _lines = [];

        public Guid Id { get; private set; } = Guid.CreateVersion7();

        public DateTimeOffset LastUpdated { get; private set; }

        public IReadOnlyList<BasketLine> Lines => _lines;

        public void Add(string name, decimal price) => _lines.Add(new BasketLine(name, Money.Create(price, "USD")));

        public void Remove(string name) => _lines.RemoveAll(line => line.Name == name);
    }

    private sealed class BasketLine
    {
        private BasketLine()
        {
        }

        public BasketLine(string name, Money price)
        {
            Name = name;
            Price = price;
        }

        public int Id { get; private set; }

        public Guid BasketId { get; private set; }

        public string Name { get; private set; } = string.Empty;

        public Money Price { get; private set; } = null!;

        public void Rename(string name) => Name = name;

        public void Reprice(decimal price) => Price = Money.Create(price, Price.Currency);
    }

    private sealed class BasketContext(string databaseName, TimeProvider clock) : DbContext
    {
        public DbSet<Basket> Baskets => Set<Basket>();

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.UseInMemoryDatabase(databaseName).AddInterceptors(new DomainEventsInterceptor(clock));

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Basket>(basket =>
            {
                basket.HasMany(b => b.Lines).WithOne().HasForeignKey(line => line.BasketId).OnDelete(DeleteBehavior.Cascade);
                basket.Navigation(b => b.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
            });
            modelBuilder.Entity<BasketLine>().OwnsOne(line => line.Price);
            modelBuilder.Entity<OutboxMessage>();
        }
    }

    private sealed class SettableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
