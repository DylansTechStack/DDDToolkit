using DTS.DDD.Abstractions.Attributes;
using DTS.DDD.Abstractions.Interfaces;
using DTS.DDD.BaseTypes;
using DTS.DDD.EntityFramework.Conventions;
using DTS.DDD.EntityFramework.Tests.Converters;
using DTS.DDD.EntityFramework.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace DTS.DDD.EntityFramework.Tests.Conventions;

[EntityId<Guid>]
public readonly partial record struct PontoonId;

[AggregateRoot<PontoonId>]
public sealed partial class Pontoon
{
    public Pontoon(PontoonId? parent = null) : base(PontoonId.Create()) => Parent = parent;

    public PontoonId? Parent { get; private set; }
}

/// <summary>A copy of another module's data. A row of this class can be written after the rows that name it, or deleted before them.</summary>
[NoForeignKey]
[AggregateRoot<Guid>]
public sealed partial class Skipper
{
    public Skipper(SkipperId id) : base(id)
    {
    }
}

/// <summary>An aggregate root that <see cref="ForeignKeyConventionTests"/> maps in no context, as one of another module.</summary>
[AggregateRoot<Guid>]
public sealed partial class Tariff
{
    public Tariff(TariffId id) : base(id)
    {
    }
}

/// <summary>The settings of a pontoon, with the id of the pontoon as the key. A pontoon can have no settings.</summary>
[AggregateRoot<PontoonId>]
public sealed partial class PontoonSettings
{
    public PontoonSettings(PontoonId id) : base(id)
    {
    }
}

/// <summary>A class as a package declares it, closed over the ids of the application.</summary>
public abstract class BookingTemplate<TId, TPontoonId>(TId id) : AggregateRoot<TId>(id)
    where TId : struct, IEntityId, IEquatable<TId>
    where TPontoonId : struct, IEntityId
{
    public TPontoonId BookedAt { get; private set; }
}

public sealed class Booking(StayId id) : BookingTemplate<StayId, PontoonId>(id);

[AggregateRoot<Guid>]
public sealed partial class Stay
{
    public Stay(PontoonId pontoon) : base(StayId.Create()) => Pontoon = pontoon;

    public PontoonId Pontoon { get; private set; }

    public PontoonId? MovedTo { get; private set; }

    /// <summary>The pontoon that the skipper asked for. The stay keeps the id after the pontoon is deleted.</summary>
    [NoForeignKey]
    public PontoonId? Requested { get; private set; }

    public SkipperId Skipper { get; private set; }

    public TariffId Tariff { get; private set; }

    public StayNightId? LastNight { get; private set; }

    public partial IReadOnlyList<StayNight> Nights { get; }
}

[Entity<Guid>]
public sealed partial class StayNight
{
    public StayNight(PontoonId pontoon) : base(StayNightId.Create()) => Pontoon = pontoon;

    public PontoonId Pontoon { get; private set; }
}

[AggregateRoot<Guid>]
public sealed partial class Basin
{
    public Basin(Guid region) : base(BasinId.Create()) => Region = region;

    [KeyPart]
    public Guid Region { get; private set; }
}

[AggregateRoot<Guid>]
public sealed partial class Sounding
{
    public Sounding(Guid region, BasinId basin) : base(SoundingId.Create()) => (Region, Basin) = (region, basin);

    public Guid Region { get; private set; }

    public BasinId Basin { get; private set; }
}

/// <summary>With <c>foreignKeys: true</c>, the id of an aggregate root of the context gets a foreign key.</summary>
public sealed class ForeignKeyConventionTests : IDisposable
{
    private readonly SqliteDatabase _db = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => _db.Dispose();

    [Fact]
    public void An_id_of_an_aggregate_root_of_the_context_gives_the_foreign_key_and_index_as_by_hand()
    {
        using var convention = new HarborContext(Postgres<HarborContext>());
        using var byHand = new ByHandContext(Postgres<ByHandContext>());

        Lines(convention).Should().Equal(Lines(byHand));

        static IEnumerable<string> Lines(DbContext context) => context.Database.GenerateCreateScript().Split('\n').Order(StringComparer.Ordinal);
    }

    [Fact]
    public void Only_these_properties_get_a_foreign_key()
    {
        using var context = new HarborContext(Postgres<HarborContext>());

        ForeignKeys(context).Should().BeEquivalentTo(
            "Pontoon.Parent -> Pontoon Restrict",
            "Stay.Pontoon -> Pontoon Restrict",
            "Stay.MovedTo -> Pontoon Restrict",
            "StayNight.Pontoon -> Pontoon Restrict",
            "Sounding.Region,Basin -> Basin Restrict");
    }

    [Fact]
    public void A_context_without_the_argument_gets_no_foreign_key()
    {
        using var context = new WithoutContext(Postgres<WithoutContext>());

        ForeignKeys(context).Should().BeEmpty();
    }

    [Fact]
    public void A_foreign_key_of_the_context_keeps_its_delete_behavior()
    {
        using var context = new CascadeContext(Postgres<CascadeContext>());

        ForeignKeys(context).Should().Contain("Stay.Pontoon -> Pontoon Cascade").And.NotContain("Stay.Pontoon -> Pontoon Restrict");
    }

    [Fact]
    public void An_index_that_starts_with_the_id_takes_the_place_of_the_index_of_the_foreign_key()
    {
        using var context = new IndexContext(Postgres<IndexContext>());

        context.Database.GenerateCreateScript().Should()
            .Contain("(\"Pontoon\", \"Tariff\")")
            .And.NotContain("ON \"Stay\" (\"Pontoon\")")
            .And.Contain("FOREIGN KEY (\"Pontoon\")");
    }

    [Fact]
    public void A_table_that_the_context_does_not_migrate_gets_no_foreign_key()
    {
        using var context = new ExcludedContext(Postgres<ExcludedContext>());

        ForeignKeys(context).Should().BeEquivalentTo("Sounding.Region,Basin -> Basin Restrict");
    }

    [Fact]
    public async Task A_save_stores_both_rows_in_one_transaction_and_the_database_refuses_an_unknown_id()
    {
        await using var context = new HarborContext(_db.Options<HarborContext>());
        await context.Database.EnsureCreatedAsync(Cancellation);

        var pontoon = new Pontoon();
        context.Add(new Stay(pontoon.Id));
        context.Add(pontoon);
        await context.SaveChangesAsync(Cancellation);

        context.Add(new Stay(PontoonId.Create()));
        await context.Invoking(row => row.SaveChangesAsync(Cancellation)).Should().ThrowAsync<DbUpdateException>();
    }

    private static DbContextOptions<TContext> Postgres<TContext>()
        where TContext : DbContext
        => new DbContextOptionsBuilder<TContext>().UseNpgsql("Host=none").Options;

    private static IEnumerable<string> ForeignKeys(DbContext context)
        => context.Model.GetEntityTypes()
            .SelectMany(static entityType => entityType.GetForeignKeys())
            .Where(static key => !key.IsOwnership)
            .Select(static key => $"{key.DeclaringEntityType.ClrType.Name}.{string.Join(',', key.Properties.Select(property => property.Name))} -> {key.PrincipalEntityType.ClrType.Name} {key.DeleteBehavior}");

    private abstract class MarinaContext(DbContextOptions options, bool foreignKeys) : DbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            configurationBuilder.AddDDDToolkitConventions(foreignKeys);
            configurationBuilder.AddEfTestsConverters();
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Pontoon>();
            modelBuilder.Entity<PontoonSettings>();
            modelBuilder.Entity<Booking>();
            modelBuilder.Entity<Skipper>();
            modelBuilder.Entity<Stay>();
            modelBuilder.Entity<Basin>();
            modelBuilder.Entity<Sounding>();
        }
    }

    private sealed class HarborContext(DbContextOptions options) : MarinaContext(options, foreignKeys: true);

    private sealed class WithoutContext(DbContextOptions options) : MarinaContext(options, foreignKeys: false);

    private sealed class ByHandContext(DbContextOptions options) : MarinaContext(options, foreignKeys: false)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Pontoon>().HasOne<Pontoon>().WithMany().HasForeignKey(row => row.Parent).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Stay>(stay =>
            {
                stay.HasOne<Pontoon>().WithMany().HasForeignKey(row => row.Pontoon).OnDelete(DeleteBehavior.Restrict);
                stay.HasOne<Pontoon>().WithMany().HasForeignKey(row => row.MovedTo).OnDelete(DeleteBehavior.Restrict);
                stay.OwnsMany(row => row.Nights, night => night.HasOne<Pontoon>().WithMany().HasForeignKey(row => row.Pontoon).OnDelete(DeleteBehavior.Restrict));
            });
            modelBuilder.Entity<Basin>().HasKey(row => new { row.Region, row.Id });
            modelBuilder.Entity<Sounding>().HasOne<Basin>().WithMany().HasForeignKey(row => new { row.Region, row.Basin }).OnDelete(DeleteBehavior.Restrict);
        }
    }

    private sealed class CascadeContext(DbContextOptions options) : MarinaContext(options, foreignKeys: true)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Stay>().HasOne<Pontoon>().WithMany().HasForeignKey(row => row.Pontoon).OnDelete(DeleteBehavior.Cascade);
        }
    }

    private sealed class IndexContext(DbContextOptions options) : MarinaContext(options, foreignKeys: true)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Stay>().HasIndex(row => new { row.Pontoon, row.Tariff });
        }
    }

    private sealed class ExcludedContext(DbContextOptions options) : MarinaContext(options, foreignKeys: true)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Pontoon>().ToTable("Pontoon", table => table.ExcludeFromMigrations());
        }
    }
}
