using Microsoft.EntityFrameworkCore.Diagnostics;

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

    [Fact]
    public async Task AChildAddedToAnInsertOnlyAggregate_IsInserted_AndTheAggregatesRowIsNotWritten()
    {
        var dbName = Guid.NewGuid().ToString();
        var clock = new SettableTimeProvider(First);
        Guid archiveId;
        await using (var context = new ArchiveContext(dbName, clock, new SaveRecorder()))
        {
            var archive = new Archive();
            archive.File("first");
            context.Archives.Add(archive);
            await context.SaveChangesAsync();
            archiveId = archive.Id;
        }

        var recorder = new SaveRecorder();
        await using (var context = new ArchiveContext(dbName, clock, recorder))
        {
            var archive = await context.Archives.Include(a => a.Items).SingleAsync();
            archive.File("second");
            var saved = await context.SaveChangesAsync();

            // Its table may refuse any UPDATE, so the save carries the child's insert and nothing else.
            Assert.Equal(1, saved);
            Assert.Equal((typeof(ArchiveItem), EntityState.Added), Assert.Single(recorder.Writes));
            Assert.Equal(EntityState.Unchanged, context.Entry(archive).State);
        }

        await using (var context = new ArchiveContext(dbName, clock, new SaveRecorder()))
        {
            var archive = await context.Archives.Include(a => a.Items).SingleAsync();
            Assert.Equal(archiveId, archive.Id);
            Assert.Equal(["first", "second"], archive.Items.Select(item => item.Label).Order());
        }
    }

    [Fact]
    public async Task AChildAddedToAnAggregateWithOnlyAConcurrencyToken_WritesTheAggregatesRow()
    {
        var dbName = Guid.NewGuid().ToString();
        var clock = new SettableTimeProvider(First);
        await using (var context = new ArchiveContext(dbName, clock, new SaveRecorder()))
        {
            var shelf = new Shelf();
            shelf.Stock("first");
            context.Shelves.Add(shelf);
            await context.SaveChangesAsync();
        }

        var recorder = new SaveRecorder();
        await using (var context = new ArchiveContext(dbName, clock, recorder))
        {
            var shelf = await context.Shelves.Include(s => s.Books).SingleAsync();
            shelf.Stock("second");
            var saved = await context.SaveChangesAsync();

            Assert.Equal(2, saved);
            Assert.Equal(2, recorder.Writes.Count);
            Assert.Contains((typeof(Shelf), EntityState.Modified), recorder.Writes);
            Assert.Contains((typeof(ShelfBook), EntityState.Added), recorder.Writes);
        }
    }

    [Fact]
    public async Task AChildRowMovedToAnotherAggregate_WritesTheOneItLeftAndTheOneItJoined_AndNoOther()
    {
        var dbName = Guid.NewGuid().ToString();
        var clock = new SettableTimeProvider(First);
        Guid leftId, joinedId, untouchedId;
        await using (var context = new BasketContext(dbName, clock))
        {
            var left = new Basket();
            var joined = new Basket();
            var untouched = new Basket();
            left.Add("moves", 1m);
            left.Add("stays", 2m);
            untouched.Add("first", 1m);
            context.AddRange(left, joined, untouched);
            await context.SaveChangesAsync();
            (leftId, joinedId, untouchedId) = (left.Id, joined.Id, untouched.Id);
        }

        clock.UtcNow = Second;
        await using (var context = new BasketContext(dbName, clock))
        {
            var baskets = await context.Baskets.Include(basket => basket.Lines).ToListAsync();
            baskets.Single(basket => basket.Id == leftId).Lines.Single(line => line.Name == "moves").MoveTo(joinedId);

            await context.SaveChangesAsync();

            Assert.Equal(Second, baskets.Single(basket => basket.Id == joinedId).LastUpdated);
            Assert.Equal(Second, baskets.Single(basket => basket.Id == leftId).LastUpdated);
            Assert.Equal(First, baskets.Single(basket => basket.Id == untouchedId).LastUpdated);
        }
    }

    [Fact]
    public async Task AChildAddedToARowThatIsNoAggregateButHasItsOwnConcurrencyToken_WritesThatRow_AndTheAggregateAboveIt()
    {
        var dbName = Guid.NewGuid().ToString();
        var clock = new SettableTimeProvider(First);
        await using (var context = new ArchiveContext(dbName, clock, new SaveRecorder()))
        {
            var cabinet = new Cabinet();
            cabinet.Fit("changed").File("first");
            cabinet.Fit("untouched").File("first");
            context.Cabinets.Add(cabinet);
            context.Cabinets.Add(new Cabinet());
            await context.SaveChangesAsync();
        }

        var recorder = new SaveRecorder();
        await using (var context = new ArchiveContext(dbName, clock, recorder))
        {
            var cabinets = await context.Cabinets.Include(c => c.Drawers).ThenInclude(drawer => drawer.Cards).ToListAsync();
            var drawers = cabinets.SelectMany(cabinet => cabinet.Drawers).ToList();
            drawers.Single(drawer => drawer.Label == "changed").File("second");
            await context.SaveChangesAsync();

            Assert.Equal(3, recorder.Writes.Count);
            Assert.Contains((typeof(DrawerCard), EntityState.Added), recorder.Writes);
            Assert.Contains((typeof(Drawer), EntityState.Modified), recorder.Writes);
            Assert.Contains((typeof(Cabinet), EntityState.Modified), recorder.Writes);
        }
    }

    [Fact]
    public async Task ARowChangedTwoLevelsDown_WritesTheAggregate_AndNotTheRowBetweenThatHasNoTokenOfItsOwn()
    {
        var dbName = Guid.NewGuid().ToString();
        var clock = new SettableTimeProvider(First);
        await using (var context = new ArchiveContext(dbName, clock, new SaveRecorder()))
        {
            var binder = new Binder();
            binder.Divide("changed").Insert("first");
            binder.Divide("untouched").Insert("first");
            context.AddRange(binder, new Binder());
            await context.SaveChangesAsync();
        }

        var recorder = new SaveRecorder();
        await using (var context = new ArchiveContext(dbName, clock, recorder))
        {
            var binders = await context.Binders.Include(b => b.Sections).ThenInclude(section => section.Sheets).ToListAsync();
            binders.SelectMany(binder => binder.Sections).Single(section => section.Label == "changed").Insert("second");
            await context.SaveChangesAsync();
        }

        Assert.Equal(2, recorder.Writes.Count);
        Assert.Contains((typeof(BinderSheet), EntityState.Added), recorder.Writes);
        Assert.Contains((typeof(Binder), EntityState.Modified), recorder.Writes);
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

        public void MoveTo(Guid basketId) => BasketId = basketId;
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

    // Neither LastUpdated nor a concurrency token: rows are only ever inserted.
    private sealed class Archive : AggregateRoot
    {
        private readonly List<ArchiveItem> _items = [];

        public Guid Id { get; private set; } = Guid.CreateVersion7();

        public IReadOnlyList<ArchiveItem> Items => _items;

        public void File(string label) => _items.Add(new ArchiveItem(label));
    }

    private sealed class ArchiveItem(string label)
    {
        public int Id { get; private set; }

        public Guid ArchiveId { get; private set; }

        public string Label { get; private set; } = label;
    }

    // A concurrency token but no LastUpdated.
    private sealed class Shelf : AggregateRoot
    {
        private readonly List<ShelfBook> _books = [];

        public Guid Id { get; private set; } = Guid.CreateVersion7();

        public Guid Stamp { get; private set; } = Guid.CreateVersion7();

        public IReadOnlyList<ShelfBook> Books => _books;

        public void Stock(string title) => _books.Add(new ShelfBook(title));
    }

    private sealed class ShelfBook(string title)
    {
        public int Id { get; private set; }

        public Guid ShelfId { get; private set; }

        public string Title { get; private set; } = title;
    }

    // An aggregate whose child row has a concurrency token and child rows of its own.
    private sealed class Cabinet : AggregateRoot
    {
        private readonly List<Drawer> _drawers = [];

        public Guid Id { get; private set; } = Guid.CreateVersion7();

        public Guid Stamp { get; private set; } = Guid.CreateVersion7();

        public IReadOnlyList<Drawer> Drawers => _drawers;

        public Drawer Fit(string label)
        {
            var drawer = new Drawer(label);
            _drawers.Add(drawer);
            return drawer;
        }
    }

    private sealed class Drawer(string label)
    {
        private readonly List<DrawerCard> _cards = [];

        public int Id { get; private set; }

        public Guid CabinetId { get; private set; }

        public Guid Stamp { get; private set; } = Guid.CreateVersion7();

        public string Label { get; private set; } = label;

        public IReadOnlyList<DrawerCard> Cards => _cards;

        public void File(string text) => _cards.Add(new DrawerCard(text));
    }

    private sealed class DrawerCard(string text)
    {
        public int Id { get; private set; }

        public int DrawerId { get; private set; }

        public string Text { get; private set; } = text;
    }

    // An aggregate whose child row has child rows and no concurrency token.
    private sealed class Binder : AggregateRoot
    {
        private readonly List<BinderSection> _sections = [];

        public Guid Id { get; private set; } = Guid.CreateVersion7();

        public Guid Stamp { get; private set; } = Guid.CreateVersion7();

        public IReadOnlyList<BinderSection> Sections => _sections;

        public BinderSection Divide(string label)
        {
            var section = new BinderSection(label);
            _sections.Add(section);
            return section;
        }
    }

    private sealed class BinderSection(string label)
    {
        private readonly List<BinderSheet> _sheets = [];

        public int Id { get; private set; }

        public Guid BinderId { get; private set; }

        public string Label { get; private set; } = label;

        public IReadOnlyList<BinderSheet> Sheets => _sheets;

        public void Insert(string text) => _sheets.Add(new BinderSheet(text));
    }

    private sealed class BinderSheet(string text)
    {
        public int Id { get; private set; }

        public int BinderSectionId { get; private set; }

        public string Text { get; private set; } = text;
    }

    // Registered after DomainEventsInterceptor, so it sees each entry in the state the save will write it.
    private sealed class SaveRecorder : SaveChangesInterceptor
    {
        public List<(Type Type, EntityState State)> Writes { get; } = [];

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            Record(eventData.Context!);
            return base.SavingChanges(eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Record(eventData.Context!);
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        private void Record(DbContext context) =>
            Writes.AddRange(context.ChangeTracker.Entries()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .Select(entry => (entry.Metadata.ClrType, entry.State)));
    }

    private sealed class ArchiveContext(string databaseName, TimeProvider clock, SaveRecorder recorder) : DbContext
    {
        public DbSet<Archive> Archives => Set<Archive>();

        public DbSet<Shelf> Shelves => Set<Shelf>();

        public DbSet<Cabinet> Cabinets => Set<Cabinet>();

        public DbSet<Binder> Binders => Set<Binder>();

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.UseInMemoryDatabase(databaseName).AddInterceptors(new DomainEventsInterceptor(clock), recorder);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Archive>(archive =>
            {
                archive.HasMany(a => a.Items).WithOne().HasForeignKey(item => item.ArchiveId);
                archive.Navigation(a => a.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
            });
            modelBuilder.Entity<Shelf>(shelf =>
            {
                shelf.Property(s => s.Stamp).IsConcurrencyToken();
                shelf.HasMany(s => s.Books).WithOne().HasForeignKey(book => book.ShelfId);
                shelf.Navigation(s => s.Books).UsePropertyAccessMode(PropertyAccessMode.Field);
            });
            modelBuilder.Entity<Cabinet>(cabinet =>
            {
                cabinet.Property(c => c.Stamp).IsConcurrencyToken();
                cabinet.HasMany(c => c.Drawers).WithOne().HasForeignKey(drawer => drawer.CabinetId);
                cabinet.Navigation(c => c.Drawers).UsePropertyAccessMode(PropertyAccessMode.Field);
            });
            modelBuilder.Entity<Drawer>(drawer =>
            {
                drawer.Property(d => d.Stamp).IsConcurrencyToken();
                drawer.HasMany(d => d.Cards).WithOne().HasForeignKey(card => card.DrawerId);
                drawer.Navigation(d => d.Cards).UsePropertyAccessMode(PropertyAccessMode.Field);
            });
            modelBuilder.Entity<Binder>(binder =>
            {
                binder.Property(b => b.Stamp).IsConcurrencyToken();
                binder.HasMany(b => b.Sections).WithOne().HasForeignKey(section => section.BinderId);
                binder.Navigation(b => b.Sections).UsePropertyAccessMode(PropertyAccessMode.Field);
            });
            modelBuilder.Entity<BinderSection>(section =>
            {
                section.HasMany(s => s.Sheets).WithOne().HasForeignKey(sheet => sheet.BinderSectionId);
                section.Navigation(s => s.Sheets).UsePropertyAccessMode(PropertyAccessMode.Field);
            });
            modelBuilder.Entity<OutboxMessage>();
        }
    }

    private sealed class SettableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
