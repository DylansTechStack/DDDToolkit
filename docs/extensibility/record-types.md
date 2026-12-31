---
title: Record types
---

# Record types

A record type is a type that a tenant makes for the records of one kind, with the fields of that type. For example, Harbor Works
has work orders of the types "Repair" and "Transport". A repair has the field `Depth`, and a transport has the field `Load`. Both
types have the field `Berth`. A type is a row in the copy of the tenant, so a new type needs no release of the application.

The diagram shows the fields of three work orders. Purple: the record types of Harbor Works; green: the fields that a work order
of the type has; grey: a work order without a type, which has only the field for every work order.

```mermaid
flowchart LR
    repair["<b>Repair</b><br/><small>record type</small>"] --> depth["<b>Depth</b><br/><small>Repair</small>"]
    repair --> berth["<b>Berth</b><br/><small>Repair, Transport</small>"]
    transport["<b>Transport</b><br/><small>record type</small>"] --> berth
    transport --> load["<b>Load</b><br/><small>Transport</small>"]
    repair --> description["<b>Description</b><br/><small>every work order</small>"]
    transport --> description
    none["<b>No type</b>"] --> description
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
    class repair,transport strong
    class depth,berth,load,description good
    class none muted
```

## Turning on record types

`HasRecordTypes` of `[Extensible]` turns on the record types of a class. The default is `false`.

**Works.Domain/WorkOrder.cs**

```csharp {2}
[AggregateRoot<Guid>]
[Extensible("Works.WorkOrder", HasRecordTypes = true)]
public sealed partial class WorkOrder
{
    [OfTenant]
    public TenantId TenantId { get; private set; }
}
```

- The generator writes the property `RecordType`, which holds the key of the type, and the method `ChangeRecordType`.
- `AddExtensibility` maps the column `RecordType` in the table of the work orders, and the table `RecordTypes` for the types.
- A supplied field cannot name a record type, because the tenant makes the types. The class with the fields throws an
  `ArgumentException` at start-up when a supplied field has `RecordTypes`.
- The key of a field is unique for all work orders. A work order keeps its values when its type changes, so two types cannot use
  one key for two fields.

## Changing the record types of a tenant

`IRecordTypeService` changes the types in the copy of the current tenant. The service does not check the caller. Put an access
attribute on the request, such as `[RequiresPermission("works.fields.manage")]`.

**Works.Application/WorkOrders/AddWorkOrderType/AddWorkOrderType.cs, the call**

```csharp
var added = await recordTypes.AddAsync<WorkOrder>(
    new NewRecordType(new FieldLabel([new("en", "Large repair"), new("nl", "Grote reparatie")]))
    {
        Description = "A repair that needs a crane.",
        Icon = "crane",
        WithFieldsOf = "repair",
    },
    cancellationToken);
```

| Method | What it does |
|---|---|
| `AddAsync` | Adds a type after the last type. The key comes from the label, so "Large repair" gets the key `large_repair`. `Key = FieldKey.Create("repair_l")` of `NewRecordType` gives another key. |
| `RenameAsync`, `DescribeAsync`, `SetIconAsync` | Change the label, the description or the icon. The key stays the same. |
| `SetParentAsync` | Puts a type below another type, or at the top. |
| `AllowPlaceAsync`, `DisallowPlaceAsync` | Add and remove a place that a record of the type can have in a hierarchy of records. |
| `SetReleaseAsync`, `ClearReleaseAsync` | Set and remove the moment from which an audience sees the records of the type. |
| `MoveAsync` | Moves a type in the list. The subtypes of a type come directly after that type. |
| `ArchiveAsync`, `RestoreAsync` | Archive a type and restore it. |

- With `WithFieldsOf`, every field of "Repair" also belongs to "Large repair". The two types share the fields, so a new label of the
  field `Depth` shows in both types.
- A work order keeps an archived type. `ChangeRecordType` refuses an archived type for another work order. The service has no
  method that deletes a type.
- `Icon` is the name of an icon. The application has the list of icons, and checks the name.
- A tenant adds at most 500 types to a record kind.
- `GetSchemaAsync<WorkOrder>` of `IFieldService` returns the types in `FieldSchema.RecordTypes`, with the archived types.

## Subtypes

A subtype is a record type below another type. A subtype has the fields of the type above it and its own fields. For example, Harbor
Works puts "Quay repair" below "Repair". A quay repair has the field `Depth` of a repair, and the field `Quay wall`.

The diagram shows the fields of the two types. Purple: the record types; green: the fields that a quay repair has.

```mermaid
flowchart LR
    repair["<b>Repair</b><br/><small>record type</small>"] --> quay["<b>Quay repair</b><br/><small>subtype</small>"]
    repair --> depth["<b>Depth</b><br/><small>Repair</small>"]
    quay --> wall["<b>Quay wall</b><br/><small>Quay repair</small>"]
    quay -- from Repair --> depth
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    class repair,quay strong
    class depth,wall good
```

**Works.Application/WorkOrders/AddWorkOrderType/AddWorkOrderType.cs, the calls**

```csharp
var added = await recordTypes.AddAsync<WorkOrder>(
    new NewRecordType(new FieldLabel([new("en", "Quay repair")])) { Parent = "repair" },
    cancellationToken);

var moved = await recordTypes.SetParentAsync<WorkOrder>("large_repair", "repair", cancellationToken);
```

- `RecordTypes` of the field `Depth` keeps the one key `repair`. A field that the tenant adds to "Repair" later is also on a quay repair.
- `RecordType.Parent` has the key of the type above. `schema.SubtypesOf("repair")` returns the keys of the subtypes, for example for a filter
  that shows every repair.
- `schema.For`, `schema.Read`, `schema.Missing` and `ChangeFields` count the fields of the type above. `schema.AppliesTo(field, recordType)`
  does too. `field.AppliesTo(recordType)` checks only the list of the field.
- A subtype has no subtypes. `SetParentAsync` and `AddAsync` return `Extensibility.RecordType.Parent-Refused` when the type above is a
  subtype. `SetParentAsync` also returns that refusal when the type has subtypes.
- `SetParentAsync` with `null` puts the type at the top. Its records keep the values of the fields that the type loses, and
  `schema.ReadOfOtherRecordTypes` returns these values.
- `ArchiveAsync` of a type does not archive its subtypes. A new subtype below an archived type is refused.
- `WithFieldsOf` adds the new type to each field of the other type. A later field of the other type is not on the new type. Use `Parent`
  when the new type follows the other type.

## Places in a hierarchy of records

Some records form a hierarchy. For example, a work order of Harbor Works can be a part of another work order. A painting job is then
directly below a repair. The tenant sets the places of a type. A place is the type of the record directly above, or the top of the hierarchy.

The diagram shows the places of the type "Painting". Purple: the type; green: a place that the tenant allowed; red: a place that is refused.

```mermaid
flowchart LR
    painting["<b>Painting</b><br/><small>record type</small>"] --> repair["<b>Repair</b><br/><small>allowed</small>"]
    painting --> top["<b>Top</b><br/><small>allowed</small>"]
    painting --> transport["<b>Transport</b><br/><small>refused</small>"]
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef bad fill:#c93c3c24,stroke:#c93c3c
    class painting strong
    class repair,top good
    class transport bad
```

**Works.Application/WorkOrders/AllowWorkOrderTypePlace/AllowWorkOrderTypePlace.cs, the calls**

```csharp
var belowRepair = await recordTypes.AllowPlaceAsync<WorkOrder>("painting", "repair", cancellationToken);
var atTheTop = await recordTypes.AllowPlaceAsync<WorkOrder>("painting", null, cancellationToken);
```

- A record of a type without places can be at the top or below a record of any type. After the first call of `AllowPlaceAsync`,
  `AllowsPlace` returns `true` only for the places in `RecordType.Places`. After `DisallowPlaceAsync` removes the last place, `AllowsPlace`
  returns `true` for every place again.
- A type can have its own key as a place. For example, a repair can be directly below another repair.
- Extensibility stores no link from a record to the record above it. Your command checks the place when a person makes or moves a record:

  ```csharp
  if (!schema.AllowsPlace(workOrder.RecordType!, above?.RecordType))
  {
      return new PlaceNotAllowed(workOrder.RecordType!);
  }
  ```

- `AllowsPlace` returns `false` when the tenant has no type with one of the keys.
- `DisallowPlaceAsync` moves no record. A painting job that is below a repair stays there.
- `Parent` gives a subtype the fields of the type above it. A subtype without places has the places of the type above it.
- A place below "Repair" is also a place below the subtypes of "Repair". For example, a painting job can be below a quay repair.

## Showing records to an audience

An audience is a group of readers from outside the tenant. For example, Harbor Works has the audiences `client` and `subcontractor`. The
application has the list of audiences and decides which audience a caller belongs to. The tenant sets two things:

- Per record type, the moment from which an audience sees a record of the type.
- Per field, which audiences see the field.

The diagram shows one repair of Harbor Works for its client. Purple: the settings of the tenant; green: what the client reads; red: what
the client does not read.

```mermaid
flowchart LR
    type["<b>Repair</b><br/><small>client: Manual</small>"] --> released["<b>Quay wall</b><br/><small>released</small>"]
    type --> waiting["<b>Bollard</b><br/><small>not released</small>"]
    released --> solution["<b>Solution</b><br/><small>client</small>"]
    released --> costs["<b>Costs</b><br/><small>no audience</small>"]
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef bad fill:#c93c3c24,stroke:#c93c3c
    class type strong
    class released,solution good
    class waiting,costs bad
```

| Moment | When the audience sees a record |
|---|---|
| `Never` | Never. This is the default. |
| `Manual` | After a person released the record. |
| `Condition` | After the condition is true. With `IsAutomatic` the application then releases the record. Without `IsAutomatic` a person releases it. |
| `Immediate` | At once. |

**Works.Application/WorkOrders/ShowWorkOrdersToClient/ShowWorkOrdersToClient.cs, the calls**

```csharp
var client = AudienceKey.Create("client");

var repairs = await recordTypes.SetReleaseAsync<WorkOrder>(
    "repair",
    new RecordTypeRelease(client, ReleaseMoment.Condition) { Condition = ReleaseCondition.Filled(FieldKey.Create("solution")) },
    cancellationToken);

var solution = await fields.SetVisibleToAsync<WorkOrder>(new FieldAddress(FieldKey.Create("solution")), [client], cancellationToken);
```

- `ReleaseCondition.Filled(field)` is true when the field has a value. `ReleaseCondition.OnField(field, options)` is true when the field has one
  of the options. `ReleaseCondition.OnProperty("Status", "Final")` is true when a property of the record has one of the values.
- `schema.IsTrue(condition, workOrder.Fields, workOrder.RecordType, property)` returns whether the condition is true. `property` is a function of the
  application that returns the value of a property by name.
- `schema.ReleaseTo(workOrder.RecordType, client)` returns the setting. A subtype without a setting for the audience has the setting of the
  type above it.
- `schema.VisibleTo(client)` returns a schema with only the fields that the client sees. Use that schema for `Read`, a filter, an order and an
  export when the caller is a client.
- Extensibility stores no release of a record and refuses no caller. The application stores the release, and its `[RowAccess]` rule selects the
  released records.
- A changed setting does not change the releases that exist.
- A new field has no audience, so nobody outside the tenant sees the field before the tenant shows it.

## Choosing the types of a field

A field belongs to every work order, or to one or more types. `RecordTypes` of a `FieldDefinition` has the keys of the types. An
empty list means every work order.

**Works.Application/WorkOrders/AddWorkOrderField/AddWorkOrderField.cs, the calls**

```csharp
var depth = await fields.AddAsync<WorkOrder>(
    new NewField(new FieldLabel([new("en", "Depth")]), FieldType.Number) { RecordTypes = ["repair"] },
    cancellationToken);

var shared = await fields.SetRecordTypesAsync<WorkOrder>(new FieldAddress(FieldKey.Create("depth")), ["repair", "transport"], cancellationToken);
```

- `SetRecordTypesAsync` replaces the list of types. The key and the values of the field stay.
- `schema.For("repair")` returns the fields of a repair in form order. `schema.For()` returns the fields of a work order without a
  type.
- `schema.Read(workOrder.Fields, workOrder.RecordType)` returns the values of the fields that the type has.

## Changing the type of a record

**Works.Application/WorkOrders/ChangeWorkOrderType/ChangeWorkOrderType.cs, the call**

```csharp
var schema = await fields.GetSchemaAsync<WorkOrder>(cancellationToken);
var changed = workOrder.ChangeRecordType(schema, "transport");
```

- `ChangeRecordType` deletes no value. For example, Leo changes a repair with the depth `4` to a transport. The work order keeps the
  depth in the column `Fields`. The form of a transport does not show the depth, and the depth is back when Leo changes the type to
  "Repair" again.
- `schema.ReadOfOtherRecordTypes(workOrder.Fields, workOrder.RecordType)` returns the values that the type does not show.
  `ChangeFields` with `FieldInput.Empty(key)` clears such a value, and refuses a new value for the field.
- `ChangeRecordType(schema, null)` gives a work order without a type.
- The work order raises `RecordTypeChanged` with the old and the new key.
- Your class can refuse a change in the partial method `OnChangingRecordType(string? recordType, ref Error? error)`, for example for
  a completed work order.
- `[RowAccess]` rules of the work order decide who may write the column `RecordType`.

## Record types of the application

An application can have its own list of types, for example the installation types `pump` and `valve` in code. The class then has no
`HasRecordTypes`, and the application passes the key of the type.

```csharp
[AggregateRoot<Guid>]
[Extensible("Works.Installation")]
public sealed partial class Installation;

installation.ChangeFields(schema, inputs, recordType: "pump");
```

- A supplied field can name a type of the application: `RecordTypes = ["pump"]`.
- Extensibility does not check whether the application has the type.
- Two fields without a type in common can have one key, for example a `pressure` of `pump` and a `pressure` of `valve`. `FieldAddress`
  then names the field with its key and one of its types: `new FieldAddress(FieldKey.Create("pressure"), "pump")`. With
  `KeysAreUniqueAcrossRecordTypes = true` on `[Extensible]`, the second field gets the key `pressure_2`.

## Record types in GraphQL

`AddExtensibilityTypes()` adds the type `RecordType` with `key`, `label`, `labels`, `description`, `icon`, `parent`, `places`, `releases` and `isArchived`.
A place is a `RecordTypePlace` with the field `above`. `above` has the key of the type of the record directly above, or `null` for the top.
A `RecordTypeRelease` has `audience`, `moment`, `condition` and `isAutomatic`. `FieldDefinition` has `recordTypes` and `audiences`. The package adds no query and no mutation.

The module Inspections of the [Tenancy sample](../tenancy/the-sample.md) has record types on its inspections:

```graphql
query {
  inspectionRecordTypes { key label(language: "nl") icon parent isArchived places { above } }
  inspectionRecordTypesBelow(above: "crane_inspection") { key }
  inspectionFields { key recordTypes }
}

mutation {
  inspectionRecordTypeAdd(input: { label: [{ language: "en", text: "Crane inspection" }] }) { recordType { key } }
  inspectionRecordTypePlaceAllow(input: { key: "repeat_inspection", above: "crane_inspection" }) { recordType { places { above } } }
  inspectionRecordTypeReleaseSet(input: { key: "crane_inspection", audience: "client", moment: manual }) { recordType { releases { audience moment } } }
  inspectionFieldAudiencesSet(input: { field: { key: "remarks" }, audiences: ["client"] }) { fieldDefinition { audiences } }
}
```

- The mutations `inspectionRecordTypeAdd`, `inspectionRecordTypeParentSet`, `inspectionRecordTypePlaceAllow`, `inspectionRecordTypePlaceDisallow`,
  `inspectionRecordTypeReleaseSet`, `inspectionRecordTypeArchive`, `inspectionFieldRecordTypesSet` and `inspectionFieldAudiencesSet` need the permission `inspections.fields.manage` at the tenant.
- `inspectionRecordTypesBelow` returns the types for the picker of a follow-up inspection. The handler of the query filters the types with
  `AllowsPlace`.
- `inspectionRecordTypeAdd` takes a `key`. Without a key, the key comes from the label.
- The mutation `inspectionRecordTypeChange` changes the type of one inspection. The caller needs `inspections.record` on the project of
  the inspection.

## Migration from the property `Subtype`

Before record types, a field had one `Subtype`. `dotnet ef migrations add` writes a migration that drops the column `Subtype` before it adds
the column `RecordTypes`, so the values of `Subtype` are lost. Move the `DropColumn` of `Subtype` below the `AddColumn` of `RecordTypes`, and
put this statement between them:

```csharp
migrationBuilder.Sql(
    """
    UPDATE "Works"."FieldDefinitions" SET "RecordTypes" = jsonb_build_array("Subtype") WHERE "Subtype" IS NOT NULL;
    """);
```

The migration drops the unique index `UX_FieldDefinitions_Key`. The aggregate of the copy checks the keys, and the column `Version` of the
copy refuses the second of two concurrent changes.
