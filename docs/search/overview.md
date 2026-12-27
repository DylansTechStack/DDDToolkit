---
title: Search
sidebar_label: Overview
slug: /search
---

# Search

Search is a supporting domain of DTS Pro for one search box that finds records of several modules. A class with
`[Searchable]` names the properties to search in. `ISearchService` returns the first hits of a class and the number of
records that match. Row level security (RLS) leaves out the records that the caller may not read.

## Scope of Search

- **One query per class.** A search reads the table of the class. The packages add no index table, no migration and no
  background work.
- **Every word matches.** `quay north` finds the records that hold both words, in any order. The search uses the first 6
  words of a text.
- **Accents and case make no difference.** `kupper` finds `Küpper`.
- **The best match first.** A record with the typed code comes first, then a record with the typed title, then a title that
  starts with the word. The table on [Using Search](./using-search.md#the-order-of-the-hits) has every step.
- **Three hits and a count.** A search returns 3 hits by default, and the count stops at 100. `SearchOptions` sets other
  numbers.
- **Your rule per record.** The class writes `IsSearchable()`. The generator turns the body into a filter of the query, so
  the database leaves out a record for which the method returns `false`.
- **The caller's records.** The query runs as the caller. A record that the RLS policies leave out is in neither the hits
  nor the count.

Search checks no permission and has no GraphQL type or route. The request of the application decides who may search.

## The packages

| Package | Contents |
|---|---|
| `DylansTechStack.Pro.Search` | `[Searchable]`, `ISearchService`, `SearchHit`, `SearchResult`, `SearchOptions` and the generator. No database in it. |
| `DylansTechStack.Pro.Search.EntityFramework` | `AddSearch<TContext>()`, `ISearchRows` for a context line and a badge, and the query on Postgres. |

## How the pieces connect

The diagram shows the types of Search and the two that an application writes for a class. Purple: the service that searches; green:
the class of the application and its rows; grey: the interface that the generator adds.

```mermaid
classDiagram
    direction LR
    class ISearchService {
        SearchAsync(text)
    }
    class Project {
        <<Searchable>>
        IsSearchable()
    }
    class ISearchable~TSelf~
    class ISearchRows~TRecord, TContext~ {
        Rows(db)
    }
    class SearchRow~TRecord~ {
        Subtitle, Badge
    }
    class SearchResult~TRecord, TId~ {
        Total
    }
    class SearchHit~TRecord, TId~ {
        RecordId, Title, Code
        Subtitle, Badge
    }
    ISearchService --> Project : searches one class
    ISearchService --> SearchResult : returns
    SearchResult --> SearchHit : many hits
    Project ..|> ISearchable : implements
    ISearchRows --> SearchRow : one per record
    SearchRow --> Project : describes
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
    cssClass "ISearchService" strong
    cssClass "Project,ISearchRows" good
    cssClass "ISearchable" muted
```

- **`[Searchable]`** marks the class. The sample marks `Project` and `Inspection`.
- **`ISearchable<TSelf>`** is the interface that the generator adds to the class, for example `ISearchable<Project>`. The interface
  declares `IsSearchable()`, so a class without the method does not compile.
- **`AddSearch<TContext>()`** registers the searchable classes of a module. `Projects.Infrastructure` calls
  `AddSearch<ProjectsContext>()`.
- **`ISearchRows<TRecord, TContext>`** adds a context line and a badge to the hits. The sample gives a closed project the badge
  `closed`.
- **`ISearchService`** searches one class. `SearchProjectsHandler` calls `SearchAsync<Project, ProjectId>`. Each search has a context of
  its own, so searches run at the same time.

## The sample

The Tenancy sample of DTS Pro has the GraphQL field `search`. Juno works on the project Pier 7 and types "pier". The field
`projects` returns Pier 7, and the field `inspections` returns the inspections with that word in the title. Tove works
in South Bay and does not see Pier 7. The same search returns no hit and the count 0 for Tove.

- [Using Search](./using-search.md) has the attribute, the registration, the request and the GraphQL fields.
