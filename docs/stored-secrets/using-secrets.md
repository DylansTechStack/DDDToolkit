---
title: Store and read secrets
sidebar_label: Using secrets
slug: /stored-secrets/using-secrets
---

# Store and read secrets

The steps are: declare a class, register Secrets, store a value and read it. The code comes from the module Inspections of the
Tenancy sample. The [overview](./overview.md) shows how the classes connect.

## Declare the class

**Inspections.Domain/Aggregates/StoredSecrets/StoredSecret.cs**

```csharp
[StoredSecretAggregate<StoredSecretId>]
public sealed partial class StoredSecret
{
    public const string WeatherKey = "weather-key";

    [OfTenant]
    public TenantId TenantId { get; private set; }

    public void SetTenant(TenantId tenant) => TenantId = tenant;
}
```

`TenantId` and the kind `weather-key` are parts of the sample. The template adds the kind, the generation, the hint, the times
and the encrypted value. The columns with the encrypted values carry `[Bookkeeping]` and `[Secret]`, so a GraphQL type that binds
by convention leaves them out and a log masks them.

The context maps the table. The unique index of the sample allows one key per tenant that was not revoked.

**Inspections.Infrastructure/Persistence/InspectionsContext.cs**

```csharp
modelBuilder.AddStoredSecrets();
modelBuilder.Entity<StoredSecret>()
    .HasIndex(secret => new { secret.TenantId, secret.Kind })
    .IsUnique()
    .HasFilter("\"RevokedAt\" IS NULL");
```

## Register Secrets

**Inspections.Infrastructure/InspectionsInfrastructure.cs**

```csharp
services.AddSecrets<StoredSecret>(options => options.AddKind(StoredSecret.WeatherKey));
services.AddSecretsEntityFramework<InspectionsContext>();
services.AddSecretsDataProtection();
```

`AddKind` takes a second argument for the options of a kind, for example `kind => kind.MaxLength = 20_000` for a certificate.

| Option of a kind | Default | What it does |
|---|---|---|
| `HintLength` | 2 | How many of the last characters the hint has, from 0 to 8. A value with fewer characters than eight times this number gets no hint. |
| `MaxLength` | 4096 | The longest value, in characters. |

Every host that reads a secret needs the same Data Protection key ring. For example, an API stores the key and a worker process
reads the key. Both hosts then call `AddDataProtection()` with the same application name and the same key storage. When the key
ring is lost, a read returns `Secrets.Secret.Unreadable` and the tenant has to store the value again.

## Store or replace a value

The command carries the value in a member with `[Secret]`. The handler saves once.

**Inspections.Application/Weather/Commands/StoreWeatherKey.cs**

```csharp
[RequiresPermission(InspectionPermissionNames.ManageWeather)]
public sealed partial record StoreWeatherKeyCommand([Secret] string ApiKey) : IResultCommand, IInspectionsRequest;

var stored = await keys.FindAsync(cancellationToken) is { } current
    ? await secrets.ReplaceAsync(current.Id, command.ApiKey, cancellationToken: cancellationToken)
    : await secrets.StoreAsync(StoredSecret.WeatherKey, command.ApiKey, secret => secret.SetTenant(access.CurrentTenant.Id), cancellationToken);
if (stored.IsFailure)
{
    return stored.Error;
}

await keys.SaveAsync(cancellationToken);
```

`secrets` is an `ISecretService<StoredSecret, StoredSecretId>`, and `keys` is a repository of the sample.

`ReplaceAsync` deletes the old value at once. With `keepPreviousFor: TimeSpan.FromDays(1)` the old value stays in the row for a
day. Use that time for a value that another system also holds, such as the key that signs a webhook. `ReadAllAsync` returns both
values during that day, so the application accepts a signature of either value. `DropPreviousAsync` ends the time earlier.

## Read a value

**Inspections.Application/Weather/Queries/CheckWeatherKey.cs**

```csharp
var key = await secrets.ReadAsync(current.Id, cancellationToken);
return key.IsFailure ? key.Error : await weather.AcceptsAsync(key.Value.Value, cancellationToken);
```

Use the value in the call to the other system. Do not return the value from a query, because the caller then gets the secret.

| Error | When |
|---|---|
| `<prefix>.<name>.NotFound` of `NotFound<StoredSecret>`, such as `Inspections.StoredSecret.NotFound` | The scope of the caller, such as the tenant, has no secret with the id. |
| `Secrets.Secret.Revoked` | The secret was revoked. |
| `Secrets.Secret.Unreadable` | The vault cannot return the value. The log holds the exception. |
| `Secrets.Secret.Length-Invalid` | The value is empty or longer than `MaxLength`. |
| `Secrets.Secret.Kind-Unknown` | `AddSecrets` has no kind with the name. |

The prefix of `NotFound<StoredSecret>` is the error prefix of the module of the secret class. The name is the class name without
`Aggregate`. `[ErrorName]` on the class changes both.

## Revoke a value

`RevokeAsync(id)` deletes the value and sets `RevokedAt`. The row keeps the hint and the times, for example for a history on a
screen. A revoked secret cannot get a new value. The next `StoreAsync` adds a new row.

## Row access on Supabase

The table needs a `[RowAccess]` rule. The rule of the sample lets a seat with the permission read and write the rows of its tenant.

**Inspections.Infrastructure/Access/WeatherManagersStoreTheWeatherKey.cs**

```csharp
[RowAccess<StoredSecret>(RowOperations.Read | RowOperations.Create | RowOperations.Change, To = [RowAccessRoles.User])]
public static partial class WeatherManagersStoreTheWeatherKey
{
    public static bool Allows(StoredSecret secret, IRowUser user) => user.HoldsAtTenant(InspectionPermissionNames.ManageWeather);
}
```

A job that reads the secret as system work in the tenant needs a rule for `RowAccessRoles.SystemIn` as well.

## Store the values in another vault

Implement `ISecretVault` and register the class in place of `AddSecretsDataProtection()`.

- `WriteAsync` gets the kind, the id and the generation of the secret with the value. The text that `WriteAsync` returns goes into the column
  `Reference`, for example the name of the value in the vault.
- `ReadAsync` gets that text back. `ReadAsync` throws `SecretUnreadableException` when the vault has no value for the text.
- `DeleteAsync` deletes the value of one generation.

A vault outside the database takes no part in the transaction. A rollback after `StoreAsync` leaves a value in the vault without
a row. A rollback after `RevokeAsync` leaves a row whose value is gone, and a read of the row returns
`Secrets.Secret.Unreadable`.
