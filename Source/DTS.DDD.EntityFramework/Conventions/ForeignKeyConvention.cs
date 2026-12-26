using DTS.DDD.Abstractions.Attributes;
using DTS.DDD.Abstractions.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace DTS.DDD.EntityFramework.Conventions;

/// <summary>
/// Makes a foreign key for every property that holds the id of an aggregate root of the same context:
/// <code>
/// public BerthId Berth { get; private set; }   // FOREIGN KEY ("Berth") REFERENCES "Berths" ("Id") ON DELETE RESTRICT
/// </code>
/// <c>AddDDDToolkitConventions(foreignKeys: true)</c> adds the convention. Entity Framework adds the index of the foreign
/// key, unless another index starts with the same column.
/// <para>
/// These properties get no foreign key from the convention:
/// <list type="bullet">
///   <item>A property marked <see cref="NoForeignKeyAttribute"/>, and the id of a class marked with it.</item>
///   <item>A property that is part of a foreign key that the context configures. That foreign key keeps its delete behavior.</item>
///   <item>An id whose aggregate root the context does not map, such as the id of another module, or maps without a table that its migrations create.</item>
///   <item>An id of a child entity. The child entity is reached through its aggregate root.</item>
///   <item>An id whose type is not named after the aggregate root. <c>HarborSettings</c> with the key <c>HarborId</c> is
///     no target, because a harbor without settings has no row there. <c>BerthId</c> names <c>Berth</c> and <c>BerthAggregate</c>.</item>
///   <item>A property that a generic class declares, such as a template of Tenancy or Membership. The package maps the properties of its generic classes.</item>
///   <item>A property of a class that is stored in a JSON column.</item>
/// </list>
/// </para>
/// <para>
/// The foreign key to an aggregate root with key parts (<c>[KeyPart]</c>) covers those parts too. The convention takes the
/// property with the same name and type, and makes no foreign key for a class that lacks one of the parts.
/// </para>
/// </summary>
public sealed class ForeignKeyConvention : IModelFinalizingConvention
{
    /// <inheritdoc />
    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var entityTypes = modelBuilder.Metadata.GetEntityTypes().ToList();
        var roots = entityTypes
            .Where(static entityType => IsReferable(entityType))
            .GroupBy(static entityType => entityType.FindProperty(nameof(IEntity<IEntityId>.Id))!.ClrType)
            .ToDictionary(static sameId => sameId.Key, static sameId => sameId.First());

        foreach (var entityType in entityTypes.Where(static entityType => !entityType.IsMappedToJson() && entityType.FindPrimaryKey() is not null))
        {
            foreach (var property in entityType.GetDeclaredProperties().ToList())
            {
                // The generic classes are the templates of a package, such as a role grant of Tenancy.
                if (property.PropertyInfo is { DeclaringType.IsGenericType: false } member
                    && !Attribute.IsDefined(member, typeof(NoForeignKeyAttribute), inherit: true)
                    && !property.IsForeignKey()
                    && roots.TryGetValue(Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType, out var root)
                    && !(root == entityType && property.IsPrimaryKey()))
                {
                    Map(entityType, property, root);
                }
            }
        }
    }

    private static bool IsReferable(IConventionEntityType entityType)
        => entityType.BaseType is null
            && typeof(IAggregateRoot).IsAssignableFrom(entityType.ClrType)
            && !Attribute.IsDefined(entityType.ClrType, typeof(NoForeignKeyAttribute), inherit: true)
            && entityType.FindProperty(nameof(IEntity<IEntityId>.Id)) is { } id && IsNamedAfter(id.ClrType, entityType.ClrType)
            && entityType.FindPrimaryKey()?.Properties.Contains(id) == true
            && entityType.GetTableName() is not null
            && !entityType.IsTableExcludedFromMigrations();

    /// <summary>Whether the id is the class's own: <c>BerthId</c> of <c>Berth</c> or <c>BerthAggregate</c>.</summary>
    private static bool IsNamedAfter(Type id, Type entity)
    {
        const string Suffix = "Aggregate";
        var name = entity.Name.EndsWith(Suffix, StringComparison.Ordinal) && entity.Name.Length > Suffix.Length ? entity.Name[..^Suffix.Length] : entity.Name;
        return id.Name == name + "Id";
    }

    private static void Map(IConventionEntityType entityType, IConventionProperty id, IConventionEntityType root)
    {
        var key = root.FindPrimaryKey()!;
        var properties = new List<IConventionProperty>();
        foreach (var part in key.Properties)
        {
            var property = part.Name == nameof(IEntity<IEntityId>.Id) ? id : entityType.FindProperty(part.Name);
            if (property is null || (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) != part.ClrType)
            {
                return;
            }

            properties.Add(property);
        }

        // Entity Framework gives a required foreign key from a convention ON DELETE CASCADE. A setting with the source
        // DataAnnotation overrides a setting with the source Convention, so fromDataAnnotation keeps Restrict.
        entityType.Builder.HasRelationship(root, properties, key, fromDataAnnotation: true)
            ?.IsUnique(false, fromDataAnnotation: true)
            ?.OnDelete(DeleteBehavior.Restrict, fromDataAnnotation: true);
    }
}
