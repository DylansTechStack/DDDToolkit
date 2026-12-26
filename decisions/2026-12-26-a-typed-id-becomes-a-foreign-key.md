# A context makes the foreign keys from the types of the ids

- Date: 2026-12-26
- Status: Accepted
- Decided by: the owner
- Design: None

## Context

An aggregate refers to another aggregate with a typed id, such as `BerthId`. A context wrote
`HasOne<Berth>().WithMany().HasForeignKey(...)` for each of these ids to get a foreign key. An id without that line had no
foreign key, and nothing reported the missing line. The type of the id already names the aggregate root.

## Decision

`AddDDDToolkitConventions(foreignKeys: true)` adds `ForeignKeyConvention`. The convention makes a foreign key with
`ON DELETE RESTRICT` for a property that holds the id of an aggregate root of the same context. The id type must be named
after the aggregate root. `[NoForeignKey]` on a property or on an aggregate root leaves the foreign key out. A foreign key
that the context configures replaces the one of the convention.

## Alternatives

- An attribute `[References]` on each property. The attribute repeats what the type of the property says.
- A foreign key for every id type that is the key of a mapped class. A settings class with the id of its parent as the key
  would become the target of every property with that id, and a parent without settings would refuse the save.
- The convention on by default. The next migration of every application would add foreign keys, and would fail on a
  database with a row that names an id that does not exist.

## Consequences

- A context needs no configuration for a reference inside the module.
- A copy of another module's data needs `[NoForeignKey]` when it arrives after the rows that name it.
- A context that turns the argument off again gets a migration that drops the foreign keys and their indexes.
