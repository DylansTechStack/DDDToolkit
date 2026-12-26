namespace DTS.DDD.Abstractions.Attributes;

/// <summary>
/// Leaves out a foreign key that <c>AddDDDToolkitConventions(foreignKeys: true)</c> makes for the id of an aggregate root.
/// <para>
/// On a property, the column gets no foreign key. Use the attribute there for a row that stays after the row it names is
/// deleted, such as a line in a history.
/// </para>
/// <para>
/// On an aggregate root, no property gets a foreign key to the table of that class. Use the attribute there for a copy of
/// another module's data that arrives later than the rows that name it, or that is deleted before them.
/// </para>
/// </summary>
/// <example>
/// <code>
/// [AggregateRoot&lt;Guid&gt;]
/// public sealed partial class Inspection
/// {
///     // The inspection stays when the berth is deleted.
///     [NoForeignKey]
///     public BerthId Berth { get; private set; }
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class)]
public sealed class NoForeignKeyAttribute : Attribute;
