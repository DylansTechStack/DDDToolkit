---
title: Recycle bin
sidebar_label: Overview
slug: /recycle-bin
---

# Recycle bin

Recycle bin is a supporting domain of DTS Pro for records that a person deletes. A deleted record waits in a list for a number of days.
A person can restore the record in that time. After the purge date, every module of the application erases its rows of the record. For example, Leo
deletes the project Pier 7 of Harbor Works. The project has an inspection in the module Inspections. That inspection is work of the project.
The purge erases the project only when Leo agreed to erase that inspection.

## Scope of Recycle bin

- **Kind.** The application declares each kind of record, such as `project`, with the module that owns the record and the other modules with data
  of the record.
- **Recycled record.** The list has one row per deleted record, with the name, the moment of the delete and the purge date.
- **Step.** A row has one step for each module of its kind. The step holds what the module counted and how many rows the module erased.
- **Work.** Work is data in a module that the purge would erase with the record, such as the inspection of Pier 7.
- **Purge.** The purge counts the data of every module, sets the result and erases the rows. The owner of the record erases last.
- **Receipt.** A module stores a receipt in its own tables when a purge starts. The module refuses new data of a record with a held receipt.
- **Kept.** The purge keeps a record with work that no person agreed to erase. The row then has the state `Kept` and a reason.

The package deletes and restores no record of the application. The command of the application changes the record, for example
to the state Closed. The package stores the list in the table `RecycledRecords` and runs the purge. The application chooses the number of days. The package has no screens. The package works
in an application without Tenancy.

## How the pieces connect

The diagram shows the classes of an application with a module Projects that keeps the list. Purple: the classes in the tables of
Projects. Each module that takes part in a purge stores the class `PurgeReceipt` in its own tables.

```mermaid
classDiagram
    direction LR
    class RecycledRecord {
        <<aggregate>>
        Kind, Record, Name
        DeletedAt, PurgeAt
        State, KeptReason
    }
    class PurgeStep {
        Module
        Count
        Rows
    }
    class PurgeReceipt {
        <<aggregate>>
        Module, Kind, Record
        State
    }
    class IRecycleBinService
    class IPurgeSource
    IRecycleBinService --> RecycledRecord : adds and purges
    RecycledRecord --> PurgeStep : one step per module
    PurgeReceipt ..> PurgeStep : reports to one step
    IPurgeSource ..> PurgeReceipt : counts and erases
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    cssClass "RecycledRecord" strong
    cssClass "PurgeStep" strong
```

- **The recycled record** is the application's class, declared with a template. Pier 7 has a row with the kind `project`.
- **A step** belongs to one module. Pier 7 has a step for the module `projects` and a step for the module `inspections`.
- **A receipt** is a class of the package. The module `inspections` stores a receipt with the state `Held` when the purge of Pier 7 starts.
- **`IRecycleBinService`** adds, restores and keeps a record, and starts the purges. For example, `AddAsync` adds the row of Pier 7.
- **`IPurgeSource`** is a class of the application in each module. The class counts and erases the rows of the module.

## The two rounds of a purge

The first round counts and the second round erases. The application writes the integration events between the modules, and the names come
from the Tenancy sample. The diagram shows the purge of Pier 7 after Leo agreed to erase its inspection. Purple: the round that erases rows.

```mermaid
sequenceDiagram
    participant P as Projects
    participant I as Inspections
    P->>I: ProjectPurgeRequestedV1
    I->>I: hold a receipt, count
    I->>P: ProjectPurgeCountedV1
    P->>P: compare the counts
    rect rgba(91, 46, 201, 0.12)
    P->>I: ProjectPurgeApprovedV1
    I->>I: erase rows
    I->>P: ProjectPurgeErasedV1
    P->>P: erase the project
    end
```

Projects takes part in both rounds through the same events. The first `ProjectPurgeApprovedV1` has `IsForOwner: false`. After the reports of the
other modules, the second event has `IsForOwner: true`, and Projects erases the project.

## Results of a purge

After the last count, the purge compares the counts with the rows of the table below. The first row that applies gives the result.

| What the modules counted | Result |
|---|---|
| Work, and the person did not agree to erase work | `Kept` with the reason `HasWork` |
| A blocker, for example a report of another project with an inspection of this project | `Kept` with the reason `Blocked` |
| More work than the person confirmed | `Kept` with the reason `Changed` |
| Something that has to change first, for example an active link with another company | The record stays `Pending`. The next run of the worker starts a new count |
| Nothing, or the work that the person confirmed | The modules erase their rows, and the state becomes `Purged` |

`FailOverdueCountsAsync` ends an attempt when a module gives no count within `CountTimeout`. After three of these attempts the record gets the state `Kept` with the reason
`PurgeFailed`.

## The packages

| Package | Contents |
|---|---|
| `DylansTechStack.Pro.RecycleBin.Abstractions` | The value objects and enums, such as `RecycledKind`, `PurgeCount` and `KeptReason`. A contracts project can reference this package. |
| `DylansTechStack.Pro.RecycleBin` | The templates, the receipt, `IRecycleBinService`, `IPurgeSource`, the domain events and the errors. The package contains no database code. |
| `DylansTechStack.Pro.RecycleBin.EntityFramework` | The tables `RecycledRecords`, `PurgeSteps` and `PurgeReceipts`, the repository, `PurgeParticipant` and the row level security of the receipts. |

## Detailed page

- [Deleting, restoring and purging a record](using-recycle-bin.md): the classes, the registration, the part of a module in the purge, the
  worker, the events and the errors.
