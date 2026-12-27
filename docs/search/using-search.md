---
title: Search records of several modules
sidebar_label: Using Search
---

# Search records of several modules

Where we are: a module stores its aggregates in Postgres through Entity Framework, and the application serves its modules
through the Fusion gateway. This page makes the projects and the inspections of the Tenancy sample searchable. A person types
"pier" and gets the hits of both modules in one GraphQL request.

## Mark the class

`[Searchable]` takes the property with the name of the record. `Code` is the property with the number or the reference that
people know the record by. The class writes `IsSearchable()`.

**Projects.Domain/Aggregates/Projects/Project.cs**

```csharp {2,5-6}
[AggregateRoot<ProjectId>]
[Searchable(nameof(Name), Code = nameof(Number))]
public sealed partial class Project
{
    /// <summary>A person finds every project.</summary>
    public bool IsSearchable() => true;

    // ...
}
```

The attribute has two more properties:

- `Also` names more properties to search in, such as `Also = ["Address.City"]`. A path with a dot reads a property of an owned
  type. A hit in one of these properties ranks below a hit in the title or the code.
- `Within` names the property with the id of the record that this record belongs to. `[Searchable(nameof(Title), Within =
  nameof(ProjectId))]` on `Inspection` puts the id of the project in `SearchHit.Within`. The search does not search in it.

## Leave out records

A record for which `IsSearchable()` returns `false` is in no search. The generator turns the body into an expression that the
query runs, so the method has one expression.

```csharp
public bool IsSearchable() => Status is not CraneStatus.Scrapped && ArchivedAt is null;
```

- The body reads mapped properties of the class, constants, enum values and `null`. It combines comparisons with `&&`, `||`
  and `!`. The patterns `is`, `is not` and `or` work too.
- [DDD13002](../diagnostics.md#ddd13002) reports a method call or a property that the class computes.
- [DDD13001](../diagnostics.md#ddd13001) reports a class that is not partial and a class without `IsSearchable()`.

`IsSearchable()` does not read the caller. The RLS policies of the table leave out the records that the caller may not read.

## Register the context

`AddSearch<TContext>()` finds the classes with `[Searchable]` in the model of the context. Each module calls the method for its
context. The context calls `UseDDDToolkit(provider)`.

**Projects.Infrastructure/ProjectsInfrastructure.cs**

```csharp
services.AddSearch<ProjectsContext>(search => search.Rows<Project, ProjectSearch>());
```

`Rows` is optional. It names a class that adds a context line (`Subtitle`) or a short word (`Badge`) to a hit. The class can join
another table of the same context.

**Projects.Infrastructure/Persistence/ProjectSearch.cs**

```csharp
internal sealed class ProjectSearch : ISearchRows<Project, ProjectsContext>
{
    public static IQueryable<SearchRow<Project>> Rows(ProjectsContext db)
        => db.Projects.Select(project => new SearchRow<Project>
        {
            Record = project,
            Badge = project.State == ProjectState.Closed ? "closed" : null,
        });
}
```

- The search also searches in `Subtitle`, so a person who types the name of the context line finds the record.
- `Badge` is a value for the client, such as a key that the client translates. The search does not search in it.
- Select one row per record. A join that gives a record two context lines gives two hits.

The start-up check `search.queries-translate` builds the query of every class. The host does not start when the context
does not map a name in the attribute.

## Search in a handler

A module writes one query per searchable class. The access attribute of the query decides who may search.

**Projects.Application/Search/Queries/SearchProjects.cs**

```csharp
[InTenant]
public sealed record SearchProjectsQuery(string Text) : IQuery<SearchResult<Project, ProjectId>>, IProjectsRequest;

public sealed class SearchProjectsHandler(ISearchService search) : IQueryHandler<SearchProjectsQuery, SearchResult<Project, ProjectId>>
{
    public async ValueTask<SearchResult<Project, ProjectId>> Handle(SearchProjectsQuery query, CancellationToken cancellationToken)
        => await search.SearchAsync<Project, ProjectId>(query.Text, cancellationToken);
}
```

- `SearchResult` holds `Total` and `Hits`. `Total` stops at `CountLimit`, so 100 means "at least 100".
- `SearchHit` holds `RecordId`, `Title`, `Code`, `Subtitle`, `Badge` and `Within`.
- A text with fewer letters and digits than `MinimumLength` returns an empty result without a query.
- The search adds no access rule to a table without RLS, so a caller finds every record that the query filters of the context
  allow. Give the class a `[RowAccess]` rule.

## Add the GraphQL fields

Each module adds a root field `search` that returns the object `SearchResults`. `[Shareable]` lets the gateway join the object of
every module.

**Projects.Api/Search/GraphQL/SearchQueries.cs**

```csharp
internal static class SearchQueries
{
    [Query]
    [Shareable]
    public static SearchResults GetSearch() => new();
}
```

**Projects.Api/Search/GraphQL/SearchResults.cs**

```csharp
internal sealed class SearchResults
{
    public async Task<SearchResult<Project, ProjectId>> GetProjectsAsync(string text, [Service] ISender sender, CancellationToken cancellationToken)
        => await sender.Send(new SearchProjectsQuery(text), cancellationToken);
}
```

`SearchResults` is internal, so the module registers it with `AddObjectType<SearchResults>()`. The module Inspections has the
same two classes with the field `inspections`. The GraphQL types get the name of the record: `ProjectSearchResult` and
`ProjectSearchHit`.

- The id of the record is the field `recordId`. A client such as Relay keeps two objects with the same `id` as one object, and
  a hit with the field `id` would overwrite the project.
- `Within` has no GraphQL field, because each class puts another type of id in it. A type class returns the record:

**Inspections.Api/Search/GraphQL/InspectionSearchHitType.cs**

```csharp
[ObjectType<SearchHit<Inspection, InspectionId>>]
internal static partial class InspectionSearchHitType
{
    public static ReferencedProject? GetProject([Parent] SearchHit<Inspection, InspectionId> hit) => new((ProjectId)hit.Within!);
}
```

## Show each result when it is ready

A client puts `@defer` on each field. The gateway sends the hits of the first module that is ready, and sends the other
modules in later parts of the same response.

```graphql
query Search($text: String!) {
  search {
    ... @defer(label: "projects") {
      projects(text: $text) { total hits { recordId title code badge } }
    }
    ... @defer(label: "inspections") {
      inspections(text: $text) { total hits { recordId title project { name } } }
    }
  }
}
```

- The client sends the header `Accept: multipart/mixed` or `Accept: text/event-stream`.
- A refusal in one field leaves the other fields as they are.
- A client that aborts the request cancels the queries. Abort the request when the person types the next letter, and wait about
  150 milliseconds after a letter before the next request.

## The order of the hits

Each word gets the points of the first line that fits. The word with the fewest points decides the order. Two records with the
same points are in the order of their title.

| The word | Points |
|---|---|
| is the code | 100 |
| is the title | 90 |
| starts the title | 70 |
| starts the code | 60 |
| starts a word in the title | 50 |
| is inside the title | 25 |
| is inside the code | 20 |
| starts a word in `Also` or the context line | 15 |
| is inside `Also` or the context line | 5 |

## Limits and speed

`services.Configure<SearchOptions>(...)` sets the limits for every search of the application.

| Property | Default | Meaning |
|---|---|---|
| `HitsPerType` | 3 | The most hits of a search |
| `CountLimit` | 100 | Where the count stops |
| `MinimumLength` | 2 | The fewest letters and digits that start a search |

A search reads every row of the tenant in the table. A measurement on Postgres 16 with 10,000 rows in the table took 30 to 95
milliseconds per search. Postgres does not use a trigram index on a table with RLS, because the `LIKE` operator is not leakproof.
A leakproof operator is one that Postgres may run before the policies.
