using DTS.DDD.Abstractions.Attributes;
using DTS.DDD.BaseTypes;
using DTS.DDD.EntityFramework.Conventions;
using DTS.DDD.EntityFramework.Tests.Converters;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace DTS.DDD.EntityFramework.Tests.Conventions;

/// <summary>A class as a package declares it, with a property that not every application uses.</summary>
public abstract class LanternTemplate(PontoonId id) : AggregateRoot<PontoonId>(id)
{
    public string Colour { get; private set; } = "green";

    public string? Supplier { get; private set; }
}

public sealed class LanternWithSupplier(PontoonId id) : LanternTemplate(id);

[Internal(nameof(Supplier))]
public sealed class Lantern(PontoonId id) : LanternTemplate(id);

/// <summary><c>[Internal]</c> on a class keeps the named members of its base classes out of the model.</summary>
public sealed class InternalInheritedMemberTests
{
    [Fact]
    public void A_class_that_names_an_inherited_property_has_no_column_for_it()
    {
        using var context = new LanternContext(new DbContextOptionsBuilder<LanternContext>().UseNpgsql("Host=none").Options);

        Columns<Lantern>(context).Should().BeEquivalentTo("Id", "Colour", "Version");
        Columns<LanternWithSupplier>(context).Should().BeEquivalentTo("Id", "Colour", "Supplier", "Version");
    }

    private static IEnumerable<string> Columns<T>(DbContext context) => context.Model.FindEntityType(typeof(T))!.GetProperties().Select(property => property.Name);

    private sealed class LanternContext(DbContextOptions<LanternContext> options) : DbContext(options)
    {
        public DbSet<Lantern> Lanterns => Set<Lantern>();

        public DbSet<LanternWithSupplier> LanternsWithSupplier => Set<LanternWithSupplier>();

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            configurationBuilder.AddDDDToolkitConventions();
            configurationBuilder.AddEfTestsConverters();
        }
    }
}
