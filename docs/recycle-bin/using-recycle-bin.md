---
title: Deleting, restoring and purging a record
sidebar_label: Deleting, restoring and purging
---

# Deleting, restoring and purging a record

This page adds a recycle bin to an application with two modules. `Projects` owns the projects and keeps the list. `Inspections` has the
inspections of a project. The Tenancy sample of DTS Pro has the same modules. [The overview](overview.md) describes the scope and the two
rounds of a purge.

## The classes

The application declares the row of the list, the step and their ids. The templates add the members. Put the id of the row in the contracts,
because the events of a purge have the id.

**Projects.Domain/RecycledRecords.cs**

```csharp
[EntityId<Guid>("RCY")]
public readonly partial record struct RecycledRecordId;

[EntityId<Guid>]
public readonly partial record struct PurgeStepId;

[RecycledRecordAggregate<RecycledRecordId>]
public sealed partial class RecycledRecord
{
    [OfTenant]
    [Bookkeeping]
    public TenantId TenantId { get; private set; }

    public void SetTenant(TenantId tenant) => TenantId = tenant;
}

[PurgeStep<PurgeStepId>]
public sealed partial class PurgeStep;
```

An application with Tenancy adds the property with `[OfTenant]`. The package calls `IRecycleBinScope<RecycledRecord>` for a new row, and
that class of the application sets the property. An application without Tenancy leaves out the property and the class.

**Projects.Infrastructure/RecycleBin/RecycleBinScope.cs**

```csharp
internal sealed class RecycleBinScope : IRecycleBinScope<RecycledRecord>
{
    public void Fill(RecycledRecord added) => added.SetTenant(new TenantId(added.Tenant!.Value));
}
```

## The kinds

`AddKind` has the kind, the module that owns the record, and the other modules with data of the record. The purge handles the kinds in the order of
the calls. Add projects before clients when a project refers to a client.

**Projects.Infrastructure/ProjectsInfrastructure.cs**

```csharp
services.AddRecycleBin(options => options.AddKind(ProjectPurge.Kind, ProjectPurge.Projects, ProjectPurge.Inspections));
services.AddScoped<IRecycleBinScope<RecycledRecord>, RecycleBinScope>();
services.AddRecycleBinEntityFramework<ProjectsContext>();   // IRecycleBinService
outbox.AddRecycleBinDomainEvents();
```

**Projects.Infrastructure/ProjectsContext.cs**

```csharp
modelBuilder.AddRecycleBin();
modelBuilder.AddDomainEventInbox(Database, schema: "projects");   // receives the reports
```

| Option | Default | Meaning |
|---|---|---|
| `CountTimeout` | 6 hours | `FailOverdueCountsAsync` ends a count that runs longer. |
| `RetryAfter` | 20 hours | The time between the start of a count and the next count of the same record. |

## Deleting a record

The command of the application closes the project and raises a domain event. A handler of the integration event adds the row to the recycle
bin.

**Projects.Infrastructure/IntegrationEvents/AddDeletedProject.cs**

```csharp
var deleted = new DeletedRecord(
    RecycledKind.Create(ProjectPurge.Kind), contract.Project.Value, contract.Tenant.Value, contract.Name,
    contract.DeletedAt, contract.DeletedAt.AddDays(30))
{
    Reference = contract.Number,
    DeletedBy = contract.DeletedBy?.Value,
    WithWork = contract.ConfirmedInspections is not null,
    ConfirmedUses = contract.ConfirmedInspections is { } count ? [new(ProjectPurge.Inspections, count)] : [],
};
var result = await bin.AddAsync(deleted, cancellationToken);
```

- `WithWork` is `true` when the person agreed to erase the work. `ConfirmedUses` has the number of rows that the person saw in the
  dialog. The purge keeps the record when a module counts more rows.
- `IsPersonal` is `true` for the name of a person, such as a contact. The purge then clears the name and the reference in the list.
- A second message about the same delete changes nothing. A person can delete a kept record again, for example to erase the work.

`RestoreAsync(kind, record)` closes the row with the state `Restored`. `KeepAsync(id)` keeps the record with the reason `ByPerson`, and the
purge skips the record. `RescheduleAsync(purgeAt)` calculates the purge date of every waiting record again after a change of the period.

`IRecycleBinService` checks no permission. Put an access attribute on the requests of the application.

## The integration events

The application maps the domain events to integration events of its contracts. Projects maps the first three events of the table, and every
module maps the last two.

| Domain event | Integration event in the sample | Handled by |
|---|---|---|
| `PurgeRequested<TRecordId>` | `ProjectPurgeRequestedV1` | Every module |
| `PurgeReleased<TRecordId>` | `ProjectPurgeReleasedV1` | Every module |
| `PurgeApproved<TRecordId>` | `ProjectPurgeApprovedV1` | Every module |
| `PurgeCounted` | `ProjectPurgeCountedV1` | Projects, with `ReportCountAsync` |
| `PurgeErased` | `ProjectPurgeErasedV1` | Projects, with `ReportErasedAsync` |

[Integration events](../integration-events.md) describes the mapping classes, the outbox and the inbox.

## The part of a module in the purge

Each module with data of the record writes one `IPurgeSource`. The owner writes one too.

**Inspections.Infrastructure/RecycleBin/InspectionPurgeSource.cs**

```csharp
internal sealed class InspectionPurgeSource(InspectionsContext context) : IPurgeSource
{
    public RecycleBinModule Module { get; } = RecycleBinModule.Create(ProjectPurge.Inspections);

    public async Task<PurgeCount> CountAsync(RecycledKind kind, Guid record, CancellationToken cancellationToken)
    {
        var project = new ProjectId(record);
        return PurgeCount.Of(new RecordUse(
            ProjectPurge.Inspections, await context.Inspections.CountAsync(row => row.ProjectId == project, cancellationToken)));
    }

    public async Task<int> EraseAsync(RecycledKind kind, Guid record, CancellationToken cancellationToken)
    {
        var project = new ProjectId(record);
        var inspections = await context.Inspections.AsTracking().Where(row => row.ProjectId == project).ToListAsync(cancellationToken);
        context.RemoveRange(inspections);
        return inspections.Count;
    }
}
```

- `PurgeCount` has three lists. `Uses` is the work that is lost, `Blockers` prevents the purge, and `WaitsFor` has to change first.
- Count only rows that a person must know about. The sample does not count the shifts of a project, and erases them with the project.
- `EraseAsync` saves nothing. `PurgeParticipant` saves the erased rows and the receipt in one save.

**Inspections.Infrastructure/InspectionsInfrastructure.cs**

```csharp
services.AddPurgeParticipant<InspectionsContext, InspectionPurgeSource>();
outbox.AddPurgeReceiptEvents();
```

**Inspections.Infrastructure/InspectionsContext.cs**

```csharp
modelBuilder.AddPurgeReceipts();
modelBuilder.AddDomainEventInbox(Database, schema: "inspections");   // receives the events of the purge
```

`PurgeParticipant` has a method for each of the three events. Write one handler class per event, because the inbox keeps the messages per consumer
name.

**Inspections.Infrastructure/IntegrationEvents/EraseForPurge.cs**

```csharp
[IntegrationEventConsumer("inspections.purge-erase")]
internal sealed class EraseForPurge(PurgeParticipant<InspectionsContext, InspectionPurgeSource> purge)
    : IIntegrationEventHandler<ProjectPurgeApprovedV1>
{
    public Task HandleAsync(ProjectPurgeApprovedV1 contract, IntegrationEventMessage message, CancellationToken cancellationToken)
        => !contract.IsForOwner
            ? purge.EraseAsync(contract.Purge.Value, RecycledKind.Create(ProjectPurge.Kind), contract.Project.Value, contract.Tenant.Value, cancellationToken)
            : Task.CompletedTask;
}
```

The handler of the module that owns the record erases when `IsForOwner` is `true`. In an application with Tenancy, the module runs the handlers as
system work in the tenant of the event, with `.Around(...)` of `AddModuleIntegrationEvents`.

## Refusing changes during a purge

`IsHeldForPurgeAsync` returns `true` from the count until the release, and after the erasure. A command that adds data to the record, and the command
that restores the record, refuse in that time.

```csharp
if (await context.IsHeldForPurgeAsync(RecycledKind.Create(ProjectPurge.Kind), project.Value, cancellationToken))
{
    return new PurgeRunning();
}
```

A seat reads no receipt. Begin system work in the tenant for this read. A command that did the check before the module stored its receipt can still add a
row. The erasure of the module removes that row too.

## The worker that starts the purges

A worker of the application calls the service on a schedule, for example every night. `ListDueTenantsAsync` reads the rows of every tenant, so the
worker calls the method in `BeginSystemBypassingRowAccess()`.

**Projects.Infrastructure/RecycleBin/PurgeDueProjects.cs**

```csharp
foreach (var tenant in await DueTenantsAsync(tenancy, cancellationToken))
{
    using var work = tenancy.BeginSystemIn(new TenantId(tenant!.Value), scope: "projects");
    await using var scope = scopes.CreateAsyncScope();
    var bin = scope.ServiceProvider.GetRequiredService<IRecycleBinService>();
    await bin.FailOverdueCountsAsync(cancellationToken);
    await bin.StartDueAsync(cancellationToken);
}

// The rule PurgeWorkerFindsDueProjects lets this work read the rows of every tenant.
async Task<IReadOnlyList<Guid?>> DueTenantsAsync(TenancyAccessManager tenancy, CancellationToken cancellationToken)
{
    using var bypass = tenancy.BeginSystemBypassingRowAccess();
    await using var scope = scopes.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<IRecycleBinService>().ListDueTenantsAsync(cancellationToken);
}
```

`StartDueAsync` starts the first kind with a record that is due. The next kind starts when no purge of an earlier kind runs. With more than one kind,
call `StartDueAsync` also after the events `RecordPurged`, `RecordKept` and `PurgeReleased`.

## Records that stay

`PurgeReleased` has `IsKept`. The value is `true` when the recycle bin keeps the record, and `false` when the purge tries again later. The handler of a
module passes the value to `ReleaseAsync`, and the receipt stores the value.

`ListKeptRecordsAsync` returns the ids of the kept records of a kind from the receipts of the module. A module uses the ids to choose between `WaitsFor`
and `Blockers`. For example, a client has two deleted projects. The module lists the pending project in `WaitsFor` and the kept project in
`Blockers`.

```csharp
var kept = await context.ListKeptRecordsAsync(RecycledKind.Create(ProjectPurge.Kind), cancellationToken);
```

When a person deletes a kept record again or restores it, the recycle bin raises `PurgeReleased` with `IsKept` `false`. The handler calls `ReleaseAsync`,
and `ListKeptRecordsAsync` no longer returns the record.

## Row level security

The generator writes the row level security (RLS) policies of the table `PurgeReceipts`. System work with a scope reads, adds and changes
receipts. Every other database role gets no privilege on the table. The project that exports the Supabase migrations needs a reference to
`DylansTechStack.Pro.RecycleBin.EntityFramework`. Without the reference, the generator writes no policy, and the database refuses every receipt.

The application writes the `[RowAccess]` rules of `RecycledRecord`. The sample has a rule for a seat that manages the settings of the
tenant, and a rule for the role `RowAccessRoles.System` of the worker. Tenancy exports the policy for system work in a tenant.

## Domain events of the list

| Event | When |
|---|---|
| `RecordRecycled` | A record was added to the recycle bin, or deleted again. |
| `RecordRestored` | A person restored the record. |
| `RecordKept` | The purge kept the record, or a person chose to keep it. The event has the reason. |
| `RecordPurged` | The owner erased the record. |

The outbox sends an event only when the application maps the event to an integration event.

## Refusals

| Refusal code | When |
|---|---|
| `RecycleBin.Kind.Unknown` | No kind with this name is declared. |
| `RecycleBin.Module.Unknown` | The kind has no step for the module. |
| `RecycleBin.Record.NotRestorable` | The purge erased the record, or erases the record now. |
| `RecycleBin.Record.NotPending` | The record does not wait for its purge date. |
| `RecycleBin.Record.NotFound` | The recycle bin has no row with the id. |
