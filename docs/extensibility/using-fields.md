---
title: Declaring and changing fields
---

# Declaring and changing fields

The examples add customizable fields to the work orders of Harbor Works, in the module Works.

## Declaring the classes

The attribute `[Extensible]` gives an aggregate root or a child entity customizable fields. The argument is the record kind, which is the kind of
record that a field belongs to. For example, `Works.WorkOrder` is the record kind of the work orders.
`[OfTenant]` of Tenancy marks the property that holds the tenant of the work order.

**Works.Domain/WorkOrder.cs**

```csharp
[AggregateRoot<Guid>]
[Extensible("Works.WorkOrder")]
public sealed partial class WorkOrder
{
    [OfTenant]
    public TenantId TenantId { get; private set; }
}
```

- `Works.WorkOrder` is the name of the record kind. The name is the module and the kind, joined by a period. The copies store
  the name, so keep the name when the class gets another name.
- The generator writes the static property `RecordKind`, the property `Fields`, and the methods `ChangeFields` and
  `ChangeFieldsByModule`.
- [DDD12001](../diagnostics.md#ddd12001) reports a class that cannot take these members.

The attribute `[SuppliedFields<WorkOrder>]` marks a static class. The `FieldDefinition` values in the class are the supplied
fields of the work orders. [DDD12002](../diagnostics.md#ddd12002) reports a class that the generator cannot read.

A supplied field is a `FieldDefinition` with these parts:

- `FieldKey` is the stable key of the field, such as `description`. The records store their values under the key.
- `FieldType` is the type of the value, such as `LongText`.
- `FieldLabel` holds the label in each language, such as `en` "Description" and `nl` "Omschrijving".
- `Position` sets the place of the field on the form. A field with position 10 comes before a field with position 20.
- `IsFilterable` allows a filter on the field.
- `Unit` is the key of the unit of a number, such as `kw`. See [The unit of a number](#the-unit-of-a-number).

**Works.Domain/WorkOrderFields.cs**

```csharp
[SuppliedFields<WorkOrder>]
public static class WorkOrderFields
{
    public static readonly FieldDefinition Description =
        new(FieldKey.Create("description"), FieldType.LongText, new FieldLabel([new("en", "Description"), new("nl", "Omschrijving")]))
        {
            Position = 10,
            IsFilterable = true,
        };
}
```

- The field types are `Text`, `LongText`, `Number`, `Boolean`, `Date`, `Option`, `Address` and `Reference`. A field of the type `Option` has a list of
  options, such as the disciplines `electrical` and `mechanical`. A value of the type `Address` is a `FieldPostalAddress` with a
  line, a postal code, a city and a country. A value of the type `Reference` refers to a person or a company. See
  [Fields that refer to a person or a company](#fields-that-refer-to-a-person-or-a-company).
- `Source` holds who writes the value. A person changes a `Declared` field. The module changes a `Measured` or an `External`
  field with `ChangeFieldsByModule`. When a tenant adds a field, `NewField.Source` sets the
  source of the field. For example, the field "Pressure" gets the source `Measured`. `SetSourceAsync` changes the source until a
  record has a value for the field.
- Read `IsRequired` in a form of your application to mark an empty field. `ChangeFields` accepts a record without the value.
  `FieldSchema.Missing` returns the required fields without a value, for an application that refuses a next step.

The class for the copies has the attribute `[EntityDefinitionAggregate<TId>]`. One class holds the copies of every record kind
of the module. For example, Harbor Works has one row for the fields of its work orders.

**Works.Domain/EntityDefinition.cs**

```csharp
[EntityId<Guid>]
public readonly partial record struct EntityDefinitionId;

[EntityDefinitionAggregate<EntityDefinitionId>]
public sealed partial class EntityDefinition
{
    [OfTenant]
    public TenantId TenantId { get; private set; }
}
```

## Tables and registration

`AddExtensibility` maps the tables. The argument `scope` names the property that holds the tenant of a copy.

**Works.Infrastructure/WorksContext.cs, the model**

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    modelBuilder.HasDefaultSchema("Works");
    modelBuilder.AddExtensibility(Database, scope: copy => copy.TenantId);
}
```

The registrations add `IFieldService`, the current tenant on a new copy, and the DataLoader.

**Works.Infrastructure/WorksInfrastructure.cs, the registrations**

```csharp
services.AddExtensibilityEntityFramework<WorksContext>();
services.AddExtensibilityTenancy<EntityDefinition, EntityDefinitionId, TenantId, SeatId>();
services.AddExtensibilityDataLoaders();
```

- `AddExtensibility` maps the tables `EntityDefinitions`, `FieldDefinitions` and `RecordTypes`, and the column `Fields` in the table of every
  `[Extensible]` class. A migration gives the existing rows the value `{}`.
- `FieldDefinitions` has the column `ChoiceLists`. An application from before this column adds a migration, and the existing rows get the value `[]`.
- Call `configurationBuilder.AddDDDToolkitConventions()` in `ConfigureConventions` of the context.
- Postgres 15 or later is required. Sqlite works for tests. On Sqlite, a filter or a sort order on a `Number`
  field does not work.
- Call `AddExtensibilityTenancy()` without type arguments in a project that declares the class for the copies and sees the
  tenant and seat classes.
- Call `outbox.AddExtensibilityDomainEvents()` in `UseOutbox` when the context has an outbox.
- Pass `scope: null` and leave out `AddExtensibilityTenancy` in an application without tenants.

## Changing the values of a record

A handler takes `IFieldService fields`. `GetSchemaAsync<WorkOrder>` returns the fields of the tenant as a `FieldSchema`.
`FieldInput` holds a new value for one field, such as the text `B1` for the field `berth`.

**Works.Application/WorkOrders/ChangeWorkOrderFields/ChangeWorkOrderFields.cs, the call**

```csharp
var schema = await fields.GetSchemaAsync<WorkOrder>(cancellationToken);
var changed = workOrder.ChangeFields(schema, [FieldInput.Text(FieldKey.Create("berth"), "B1")]);
```

- `ChangeFields` returns an error for an unknown field, a value of another type or an unknown option.
- A field that the call does not name keeps its value. `FieldInput.Empty(key)` clears a field.
- `FieldInput.Address(key, new FieldPostalAddress("Quay 4", city: "Rotterdam", country: "NL"))` gives a field an address. Every
  part of the address is optional. An address without a line, a postal code and a city clears the field.
- `schema.Read(workOrder.Fields)` returns the values with their definitions, in the order of the form.
- `FilledIn` of a value returns when the value was filled in and by whom. See
  [Who filled in a value](#who-filled-in-a-value).
- `FieldValuesChanged` holds the keys of the changed fields. The event holds no values, because a field can hold personal data.
- Your class can refuse a change in the partial method `OnChangingFields(FieldValues changed, ref Error? error)`.

### Fields of a child entity

A child entity, such as a task of a work order, can have customizable fields. Declare the class `WorkTask` with `[Entity<Guid>]`
and `[Extensible("Works.Task")]`. The tenant then has a separate list of fields for the tasks.

**Works.Domain/WorkTask.cs**

```csharp
[Entity<Guid>]
[Extensible("Works.Task")]
public sealed partial class WorkTask;
```

- A child entity raises no domain event. The method of the work order that calls `ChangeFields` of the task can raise an event
  of the work order.
- `[Extensible]` also works on a class of an entity template, such as `[ClientContact<ClientContactId>]` of Clients.
- `AddDDDToolkitConventions()` maps the tasks to the table `WorkOrderTasks` with a `jsonb` column `Fields`. The context needs no
  mapping code for the tasks.
- `DeleteAsync<WorkTask>` looks for values of the field in the tasks of the work orders. The query filters of `WorkOrder` apply
  to this query.
- The Tenancy sample has a child entity `Defect` of an inspection with the supplied fields `part`, `repaired` and
  `address`. The mutation `inspectionDefectAdd` adds a defect.

The diagram shows where the fields and the values of a work order and its tasks are. Purple: the values in the column `Fields`;
green: the list of fields of the tenant per record kind; grey: the save of the work
order, which writes the row of the work order and the rows of its tasks.

```mermaid
flowchart LR
    orders["<b>Works.WorkOrder</b><br/><small>discipline, berth</small>"] -->|checks| order["<b>WorkOrder.Fields</b><br/><small>berth: B1</small>"]
    tasks["<b>Works.Task</b><br/><small>depth</small>"] -->|checks| task["<b>WorkTask.Fields</b><br/><small>depth: 4 m</small>"]
    order --- save["Save of the work order"]
    task --- save
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
    class order,task strong
    class orders,tasks good
    class save muted
```

### Who filled in a value

The save of the context stores the moment and the actor next to each value that changed. For example, Rhea fills in the
discipline `electrical` and the berth `B1`. Leo changes the berth to `B2` a day later. The discipline keeps the moment and the seat of
Rhea, and the berth gets the moment and the seat of Leo.

The class `FieldFilledIn` holds the moment and the actor of a value. The property `FilledIn` of the value returns the
`FieldFilledIn`.

The diagram shows the save of Leo. Purple: the `FieldFilledIn` that the save writes; green: the `FieldFilledIn` that stays; grey:
the caller and the save.

```mermaid
flowchart LR
    leo["<b>Leo</b><br/><small>berth is B2</small>"] --> save["<b>SaveChanges</b><br/><small>compares with the loaded values</small>"]
    save -- "the value changed" --> berth["<b>berth</b><br/><small>Leo, 25 December</small>"]
    save -- "the value is equal" --> discipline["<b>discipline</b><br/><small>Rhea, 24 December</small>"]
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
    class berth strong
    class discipline good
    class leo,save muted
```

**Works.Application/WorkOrders/GetWorkOrder/GetWorkOrder.cs, the read**

```csharp
var values = schema.Read(workOrder.Fields);
var berth = values.Single(value => value.Key.Value == "berth");
Recorded<SeatId>? filledIn = berth.FilledIn?.ToRecorded<SeatId>();
```

- `FilledIn` holds the moment `At` and the actor `By` with a kind and an id. The column holds no name of a person.
- `ToRecorded<TSeatId>()` is in the package `DylansTechStack.Pro.Extensibility.Tenancy`. The method returns `Recorded<TSeatId>`,
  the class of `Created` and `Changed` in Tenancy.
- `FilledIn` is `null` for a value from before DTS Pro 0.72.0, and for a value that is not saved yet.
- A value of system work has the kind `System`, for example a value from an import.
- `AddExtensibilityEntityFramework` registers the interceptor that writes the `FieldFilledIn` of each changed value. The options of the context must call
  `UseDDDToolkit(provider)` to add the interceptor. The start-up check `entity-framework.toolkit-wired` and the first save refuse a
  context without the interceptor.
- The column `Fields` stores the `FieldFilledIn` of each value under the key `$filled`. A field key starts with a letter, so no field can have
  this key.

## Changing the fields of a tenant

`IFieldService` changes the copy of the current tenant. Without a copy, each change returns
`Extensibility.Fields.NotCustomizable`.

**Works.Application/WorkOrders/AddWorkOrderField/AddWorkOrderField.cs, the call**

```csharp
await fields.CreateCopiesAsync(cancellationToken);
var berth = await fields.AddAsync<WorkOrder>(new FieldLabel([new("en", "Berth")]), FieldType.Text, cancellationToken);
```

| Method | What it does |
|---|---|
| `CreateCopiesAsync` | Makes the copy of every record kind of the module. A second call keeps the existing copies. |
| `AddAsync` | Adds a field. The key comes from the label, so `Berth` gets the key `berth`. |
| `RenameAsync`, `MoveAsync`, `SetRequiredAsync`, `SetFilterableAsync` | Change a field. The key stays the same. |
| `SetSourceAsync` | Sets who writes the value, when no record has a value for the key. `SetSourceAsync` returns the refusal `Extensibility.Field.Source-Locked` when a record has a value for the key. |
| `SetUnitAsync` | Sets or removes the unit of a number, when no record has a value for the key. |
| `SetRecordTypesAsync` | Sets the record types that have the field. The key and the values stay. |
| `RemoveAsync`, `RestoreAsync` | Hide a field and show it again. The records keep their values. |
| `DeleteAsync` | Deletes a field that the tenant added, when no record has a value for the key. |
| `AddOptionAsync`, `RenameOptionAsync`, `MoveOptionAsync`, `DeleteOptionAsync` | Change the options of a field. |

- A tenant adds at most 100 fields to a record kind.
- A module can get a second record kind in a later release, for example `Works.Installation` next to `Works.WorkOrder`. A tenant
  that already has copies has no copy of `Works.Installation`. Until the tenant gets a copy, the tenant has the supplied
  fields of `Works.Installation`. The application calls `CreateCopiesAsync` again for each tenant that has the module for
  customizable fields. The call makes only the missing copy.
- A request can save a value while another request deletes the field. That value stays in the column `Fields`, and
  `FieldSchema.Read` leaves it out. `AddAsync` and `AddOptionAsync` skip a key that a record still has as a value. A new field
  `Berth` then gets the key `berth_2`.
- `IFieldService` cannot change the type or the source of a field. To get another type, the tenant deletes the field with
  `DeleteAsync` and adds a new field. `DeleteAsync` works only when no record has a value for the key.

### The unit of a number

A field with the type `Number` can have a unit. For example, the field `power` has the unit `kw`, and a form shows `5.5 kW`.
The field stores the key of the unit. The application has the list of units with the symbol of each unit, such as `kW` for `kw`.

**Works.Application/WorkOrders/AddWorkOrderField/AddWorkOrderField.cs, the check and the call**

```csharp
var unit = UnitKey.Create("kw");
if (!WorkOrderUnits.Has(unit))
{
    return new WorkOrderUnitUnknown(unit.Value);
}

var power = await fields.AddAsync<WorkOrder>(new NewField(new FieldLabel([new("en", "Power")]), FieldType.Number) { Unit = unit }, cancellationToken);
```

- `WorkOrderUnits` and `WorkOrderUnitUnknown` are classes of the application. `IFieldService` checks only the form of the key.
- A key of a unit has 1 to 63 lowercase letters, digits and underscores, and starts with a letter.
- `SetUnitAsync` returns `Extensibility.Field.Unit-Locked` when a record has a value for the field. The record stores only
  the number, so another unit would change the meaning of the number.

### Fields that refer to a person or a company

A field with the type `Reference` refers to something that already exists, such as a seat or a client. For example, Harbor Works
adds the field "Contact on site" to its work orders, and Rhea chooses Leo from the team of the work order. The record stores
`seat:` and the id of Leo. When Leo gets another name, every work order shows the new name.

The application decides in code what a person can choose. A choice list is a class with the ids for one record, for example
the team of a work order. The attribute `[ChoiceList]` gives the list a key.

A property with `[Refines]` narrows the list per field. For example, one field sets `role` to `site-manager`, and its picker
shows only the site managers of the team.

**Works.Application/WorkOrders/TeamOfTheOrder.cs**

```csharp
[ChoiceList("order-team")]
public sealed class TeamOfTheOrder(IWorkOrderTeams teams) : IChoiceList<WorkOrder, SeatId>
{
    [Refines] public string? Role { get; init; }

    public Task<IReadOnlyList<SeatId>> ListAsync(WorkOrder order, ChoiceQuery<SeatId> query, CancellationToken cancellationToken)
        => teams.ListAsync(order.Id, Role, query, cancellationToken);
}
```

- `IWorkOrderTeams` is an interface of the application that reads the team from the tables of the module.
- The generator writes `services.AddWorksChoiceLists()`, which registers every class with `[ChoiceList]` in the project.
  [DDD12003](../diagnostics.md#ddd12003) reports a class that the generator cannot register.
- The definition of a field stores the key `order-team`, so keep the key when the class gets another name.
- `ChoiceListAttribute.Kind` is the word before the id in the record. The default for `SeatId` is `seat`.
- `ChoiceListAttribute.Group` separates lists that do not go together. A list of clients with `[ChoiceList("clients", Group = "companies")]`
  cannot be in one field with `order-team`.
- The tenant sets a property with `[Refines]` when it picks the list for a field.
- `query.Search` holds the text that a person typed, and `query.Only` holds the ids that the service checks. A list that ignores
  them stays correct, except that the picker then shows ids that do not match the text.

The tenant picks the lists when it adds the field.

**Works.Application/WorkOrders/AddWorkOrderField/AddWorkOrderField.cs, a field that refers to a person**

```csharp
var label = new FieldLabel([new("en", "Contact on site")]);
var added = await fields.AddAsync<WorkOrder>(new NewField(label, FieldType.Reference) { ChoiceLists = [new FieldChoiceList("order-team")] }, cancellationToken);
```

The handler that changes the values calls `ChangeValuesAsync` of the service, because the service reads the lists.

**Works.Application/WorkOrders/ChangeWorkOrderFields/ChangeWorkOrderFields.cs, the call with references**

```csharp
var changed = await fields.ChangeValuesAsync(workOrder, command.Values, cancellationToken: cancellationToken);
```

The diagram shows how the service uses the list `order-team`. Purple: the choice list; green: what the list returns and what the
record stores; red: a person outside the team.

```mermaid
flowchart LR
    field["<b>contact_on_site</b><br/><small>field of Harbor Works</small>"] --> list["<b>order-team</b><br/><small>TeamOfTheOrder</small>"]
    list -->|ListChoicesAsync| picker["<b>Picker</b><br/><small>Leo, Rhea</small>"]
    list -->|ChangeValuesAsync| leo["<b>seat of Leo</b><br/><small>stored</small>"]
    list -->|ChangeValuesAsync| tove["<b>seat of Tove</b><br/><small>NotInChoiceList</small>"]
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef bad fill:#c93c3c24,stroke:#c93c3c
    class list strong
    class picker,leo good
    class tove bad
```

| Method | What it does |
|---|---|
| `GetChoiceLists<WorkOrder>()` | Returns the lists that the application registered, for the screen that adds a field. |
| `ListChoicesAsync(order, key, search)` | Returns the choices per list of the field, for the picker. |
| `ChangeValuesAsync(order, inputs)` | Refuses a new value that is in no list of the field, and stores the other values like `ChangeFields`. |
| `ReadValuesAsync(order)` | Returns the values with `IsAvailable` on every reference. |
| `ClearGoneAsync(order)` | Clears a value that left a list with `WhenGone.Clear`. |
| `SetChoiceListsAsync(address, lists)` | Replaces the lists of a field. The records keep their values. |

- `ChangeFields` returns `Extensibility.Value.NotChecked` for a new reference, because it reads no list.
- An id that does not exist, an id outside the lists and an id of another tenant all give the refusal `Extensibility.Value.NotInChoiceList`.
- `ListChoicesAsync` and `ChangeValuesAsync` read the lists with the access of the caller.
- `ReadValuesAsync` and `ClearGoneAsync` read the lists as system work in a new service scope, so the result is the same for every caller.

#### A person who leaves the list

Leo leaves the team of the work order. The work order keeps the reference to Leo, and `ReadValuesAsync` returns `IsAvailable` with the value
`false`. A form uses `IsAvailable` to show a notice next to the name. Rhea can still change the other fields, because the service checks only a
new reference.

The property `ChoiceListAttribute.WhenGone` has the value `Keep` by default. Set the property to `Clear` for a value that has no meaning after a
change. For example, the list `client-contacts` has the contacts of the client of the work order:

```csharp
[ChoiceList("client-contacts", Kind = "contact", WhenGone = WhenGone.Clear)]
```

The handler that changes the client calls `ClearGoneAsync` and then
saves the work order. The list gets the changed work order as its argument. A list that also reads tables sees only committed rows, because the lists
run in a new service scope. The value stays when another list of the field still has the person.

### Fields of a record type

A field with `RecordTypes` belongs to a part of the records. For example, the field `depth` belongs to the work orders of the type
"Repair". [Record types](record-types.md) shows how a tenant makes the types and chooses the types of a field.

## Filters and sort orders

`WhereFields` takes a list of `FieldFilter` values. For example, `FieldFilter.Contains` keeps the work orders with `B1` in the
field `berth`.

**Works.Infrastructure/WorkOrderRepository.cs, the query**

```csharp
var found = context.WorkOrders.WhereFields(schema, [FieldFilter.Contains(FieldKey.Create("berth"), "B1")]);
if (found.IsFailure)
{
    return found.Error;
}

var sorted = found.Value.OrderByField(schema, FieldKey.Create("berth"));
```

- The filters are `Contains`, `Is`, `AtLeast`, `AtMost`, `AnyOf`, `Empty` and `Filled`.
- A filter works on a field with `IsFilterable`.
- Only the filters `Empty` and `Filled` work on an address. `OrderByField` returns `Extensibility.Field.NotSortable` for an address
  and for a reference.
- `FieldFilter.Is` on a reference keeps the records with the same kind and the same id.
- `FieldFunctions.City(order.Fields, "site")` reads the city of an address in a `Where` that also reads other columns, for
  example a search in the title or the city. A removed field keeps its values, so check the schema for the field first.
  In the Tenancy sample, `GET /projects/{id}/inspections?defectCity=Rotterdam` returns the inspections with a defect in Rotterdam.
- Records without a value come last in both directions. An option sorts on its place in the list of the field.

## GraphQL

`AddExtensibilityTypes()` adds the types to a schema. The package adds no query and no mutation.

Each value in the list `fields` has a GraphQL type that fits the type of the field. For example, the text `B1` of the field
`berth` is a `TextFieldValue`. A number is a `NumberFieldValue`, and the chosen option of a discipline is an
`OptionFieldValue`. Every type has the `key` of the field and the definition in `field`.

```graphql
query {
  workOrders {
    fields {
      key
      field { label(language: "nl") type }
      ... on TextFieldValue { text }
      ... on NumberFieldValue { number }
      ... on OptionFieldValue { option { key label(language: "nl") } }
      ... on AddressFieldValue { address { line postalCode city country } }
    }
  }
}
```

- `field { unit }` returns the key of the unit of a number.
- The resolver of `fields` reads the schema with `IFieldSchemaDataLoader`, so one query reads the fields
  for a list of records.
- Write `IFieldSchemaDataLoader<EntityDefinition, EntityDefinitionId>` as the parameter of a resolver in a class with
  `[ObjectType<T>]`. The generator of HotChocolate cannot read the short name `IFieldSchemaDataLoader`, because another
  generator writes that name.
- `FieldValueInput` and `FieldFilterInput` are the inputs. `inputs.ToInputs()` gives the inputs of `ChangeFields`, and
  `filters.ToFilters()` gives the filters of `WhereFields`.

### References in GraphQL

`AddExtensibilityTypes(withReferences: true)` adds the types `ReferenceFieldValue`, `FieldChoices` and `ChoiceList`. A `ReferenceFieldValue` has
the kind, the text for `FieldValueInput.reference` and `isAvailable`. The module adds a field with the seat in a type
extension, and the gateway reads the name of the seat from the module Tenants.

**Works.Api/ReferenceFieldValueType.cs**

```csharp
[ExtendObjectType(typeof(ReferenceValue))]
internal static class ReferenceFieldValueType
{
    public static ReferencedSeat? GetSeat([Parent] ReferenceValue value)
        => value.Reference.Kind == "seat" ? new(SeatId.Parse(value.Reference.Id)) : null;
}
```

```graphql
query {
  workOrders {
    fields { key ... on ReferenceFieldValue { reference isAvailable seat { displayName } } }
  }
}
```

- `ReferencedSeat` is a record of the module with the id of a seat.
- `isAvailable` is `null` when the resolver used `FieldSchema.Read`, because that method reads no list.
- The gateway refuses to compose two schemas with `ReferenceFieldValue` when only one of them has the field `seat`. Pass `withReferences: true`
  only in the schemas of modules with choice lists, and add the same fields in each of these schemas.
- In the Tenancy sample, the choice list `project-inspectors` has the seats that recorded an inspection of the project.
  `inspectionFieldAdd` takes the list in `choiceLists`, and the field `fieldChoices` of an inspection returns the choices.

### Who filled in a value in GraphQL

`AddExtensibilityTypes` with a function adds the field `filledIn` to every value. The function turns the
`FilledIn` of a value into the object that the field returns, such as `Recorded<SeatId>`.

**Works.Api/WorksGraphQL.cs, the types**

```csharp
services.AddGraphQLServer("works")
    .AddTenancyRecordedTypes<SeatId>()
    .AddExtensibilityTypes(filledIn => filledIn.ToRecorded<SeatId>());
```

```graphql
query {
  workOrders {
    fields { key filledIn { at by { seat { id } } } }
  }
}
```

- `AddTenancyRecordedTypes` adds the GraphQL types `Recorded` and `Actor` of Tenancy.
- A Fusion gateway of Hot Chocolate combines the GraphQL schemas of several modules into one schema. The gateway merges the type
  `TextFieldValue` of all those schemas. A schema without `filledIn` cannot return the field. Pass the function in every
  schema of the gateway, or in none.

## Errors

| Code | When |
|---|---|
| `Extensibility.Fields.NotCustomizable` | The tenant has no copy. |
| `Extensibility.Field.Unknown` | The key is no field, or the tenant removed the field. |
| `Extensibility.Field.RecordType-Mismatch` | The field belongs to another record type. |
| `Extensibility.Field.Key-Taken` | Another field with the key belongs to one of the record types. A removed field keeps its key. |
| `Extensibility.RecordType.Unknown` | The tenant has no record type with the key. |
| `Extensibility.RecordType.Archived` | The record type is archived, so the record cannot get the type. |
| `Extensibility.RecordType.Parent-Refused` | The type above is a subtype, or the type has subtypes. A subtype has no subtypes. |
| `Extensibility.RecordType.Duplicate` | Another record type has the label or the key. |
| `Extensibility.RecordType.Limit-Reached` | The tenant added 500 record types to the record kind. |
| `Extensibility.RecordType.Key-Invalid` | The key of a type of the application is empty or has more than 100 characters. |
| `Extensibility.RecordType.Description-TooLong` | The description has more than 4000 characters. |
| `Extensibility.RecordType.Icon-TooLong` | The name of the icon has more than 64 characters. |
| `Extensibility.Field.HasValues` | A record has a value, so the field cannot be deleted. |
| `Extensibility.Field.Supplied` | The application supplies the field, so the field cannot be deleted. |
| `Extensibility.Field.Limit-Reached` | The tenant added 100 fields to the record kind. |
| `Extensibility.Field.NoOptions` | The field has another type than `Option`. |
| `Extensibility.Field.NoUnit` | The field has another type than `Number`, so it has no unit. |
| `Extensibility.Field.Source-Locked` | A record has a value, so the source cannot change. |
| `Extensibility.Field.Unit-Locked` | A record has a value, so the unit cannot change. |
| `Extensibility.Field.NotSortable` | The field has the type `Address` or `Reference`, and a list cannot sort on it. |
| `Extensibility.Field.NoChoiceLists` | The field has another type than `Reference`, so it has no choice lists. |
| `Extensibility.ChoiceList.Missing` | A field with the type `Reference` gets no choice list. |
| `Extensibility.ChoiceList.Unknown` | The application registered no list with the key for the record kind. |
| `Extensibility.ChoiceList.Mixed` | The lists have different values for `Group`. |
| `Extensibility.ChoiceList.Refinement-Invalid` | The list has no property `[Refines]` with the name, or the value is empty or has more than 200 characters. |
| `Extensibility.ChoiceList.Limit-Reached` | The field gets more than 20 lists. |
| `Extensibility.Option.InUse` | A record has the option as its value. |
| `Extensibility.Option.Limit-Reached` | The field has 200 options. |
| `Extensibility.Value.Type-Mismatch` | The value has another type than the field. |
| `Extensibility.Value.TooLong` | The text has more than 500 characters, or more than 10,000 for a long text. The line or the city of an address has more than 200, or the postal code more than 20. |
| `Extensibility.Value.Country-Invalid` | The country of an address is no code of two letters, such as `NL`. |
| `Extensibility.Value.Option-Unknown` | The field does not have the option. |
| `Extensibility.Value.NotInChoiceList` | No list of the field has the chosen value. |
| `Extensibility.Value.NotChecked` | `ChangeFields` got a new reference. Call `ChangeValuesAsync`. |
| `Extensibility.Value.NotEditable` | A person changes a measured or an external field. |
| `Extensibility.Value.TooMany` | A GraphQL input has two values. |
| `Extensibility.Filter.NotFilterable` | The field has no `IsFilterable`. |
| `Extensibility.Filter.Operator-Mismatch` | The operator does not work on the type of the field. |
| `Extensibility.Filter.Value-Mismatch` | A GraphQL filter misses the value of its operator, or has another value. |
