---
title: Stored secrets
sidebar_label: Overview
slug: /stored-secrets
---

# Stored secrets

Secrets is a supporting domain of DTS Pro for a value that the application has to read back, such as the API key that a tenant
gives for its weather service. The application stores the encrypted value in a table of the module and shows only a hint, such as
the last two characters. The packages are in DTS Pro since 0.104.0.

[Secrets in logs](../secrets.md) describes `[Secret]`, which masks a value in a log. A password that a person types to sign in
needs a hash, which nobody can read back. Secrets does not make hashes.

## Scope of Secrets

- **One transaction.** The secret and the change that needs the secret are saved together. A change that is rolled back leaves no
  row.
- **Encryption.** `DylansTechStack.Pro.Secrets.DataProtection` encrypts each value with ASP.NET Core Data Protection. The host
  chooses the place of the keys, for example a key in Azure Key Vault that wraps the key ring.
- **Hint.** The row holds the last two characters by default. A value with fewer than 16 characters gets no hint.
- **Replacement.** A new value replaces the old value at once, or the old value stays valid for a time that the caller chooses.
- **Revocation.** The row stays with its hint and its times. The value is deleted.
- **Another vault.** `ISecretVault` is the interface for the place of the value. An application can implement the interface over
  the vault of its customer. The row then holds the name of the value in that vault.

## The packages

| Package | Contents |
|---|---|
| `DylansTechStack.Pro.Secrets` | The template `[StoredSecretAggregate<TId>]`, `ISecretService`, `ISecretVault` and the errors. The package references no database and no ASP.NET Core. |
| `DylansTechStack.Pro.Secrets.EntityFramework` | The table `StoredSecrets` in a context of the application, and the registration of the service. |
| `DylansTechStack.Pro.Secrets.DataProtection` | `AddSecretsDataProtection()`, the vault that encrypts with Data Protection. |

## How the pieces connect

The diagram shows the classes of Secrets. Purple: the stored secret; green: the parts that the application writes or chooses.

```mermaid
classDiagram
    direction LR
    class StoredSecret {
        <<aggregate>>
        Kind, Generation
        Hint, Reference
        PreviousValidUntil
        RevokedAt
    }
    class Handler
    class ISecretService
    class ISecretVault
    Handler --> ISecretService : stores and reads with
    ISecretService --> StoredSecret : adds and changes
    ISecretService --> ISecretVault : encrypts with
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    cssClass "StoredSecret" strong
    cssClass "Handler,ISecretVault" good
```

- **The stored secret** is the application's class, declared with the template. The API key of the weather service of Harbor
  Works is one row with the kind `weather-key`.
- **`ISecretService`** stores, reads, replaces and revokes a secret. The handler of the application calls the service and saves.
- **`ISecretVault`** turns a value into the text in the column `Reference`, and turns the text back into the value.

## The sample

The Tenancy sample of DTS Pro stores the API key of a weather service in the module Inspections. Ada holds
`inspections.weather.manage` for the whole tenant Harbor Works.

- The mutation `weatherKeyStore` stores the key or replaces the stored key.
- The field `weatherKey` returns the hint, the generation and the times.
- The field `weatherKeyAccepted` reads the value and sends the value to the weather service.
- The mutation `weatherKeyRevoke` deletes the value.
- Juno records inspections and does not hold the permission. The access check refuses each of these requests of Juno.

[Store and read secrets](./using-secrets.md) has the code.
