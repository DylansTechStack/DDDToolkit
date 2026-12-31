---
title: Push messages to phones
sidebar_label: Push to phones
slug: /communication/phone-push
---

# Push messages to phones

`DylansTechStack.Pro.Communication.Expo` sends the push messages of [Notifications](notifications.md) to iPhones and
Android phones. The package uses the push service of [Expo](https://docs.expo.dev/push-notifications/overview/), so
the app has to be built with Expo. Leo gets a line on his phone when Ada moves his inspection.

| The package does | Your application does |
|---|---|
| Stores the Expo push token of each phone in `PushSubscriptions`. | Has an endpoint or a mutation that receives the token of the signed-in person. |
| Calls `IOutboundPolicy`, the [outbound check](../outbound/overview.md), before each message. | Returns the owner of the tokens as the destination on `OutboundChannel.Push`. |
| Sends at most 100 messages in one request, and retries. | Sets up the Expo project with the credentials of Apple and Google. |
| Reads the receipts and deletes the tokens of phones that removed the app. | Asks the person for permission, and makes the Android channel. |
| Encrypts the title and the text for a phone that registered its keys. | Makes the keys on the phone, and decrypts the message in native code of the app. |
| Puts the id of the notification and the tenant in the message. | Opens the notification when the person taps the message. |

The diagram shows the path of one message (purple: the package; green: your application; grey: the services outside
your application).

```mermaid
flowchart LR
    app["<b>Leo's phone</b><br/><small>registers its token</small>"]
    service["<b>INotificationService</b><br/><small>PushSubscriptions</small>"]
    worker["<b>Delivery worker</b><br/><small>calls IOutboundPolicy</small>"]
    transport["<b>ExpoPushTransport</b><br/><small>100 per request</small>"]
    expo["<b>Expo</b><br/><small>ticket and receipt</small>"]
    phones["<b>Apple and Google</b><br/><small>deliver to the phone</small>"]
    app --> service --> worker --> transport --> expo --> phones
    expo -->|receipt after 15 minutes| worker
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
    class service,worker,transport strong
    class app good
    class expo,phones muted
```

## Register the package

**Program.cs**

```csharp
builder.Services.AddNotifications<HarborContext>(options => options.Catalogue = HarborNotifications.Catalogue);
builder.Services.AddExpoPush(expo =>
{
    expo.AccessToken = builder.Configuration["Communication:Expo:AccessToken"];
    expo.HiddenTitle = language => language.TwoLetterISOLanguageName == "nl" ? "Nieuwe melding" : "New notification";
});
```

| Option | What it does | Default |
|---|---|---|
| `AccessToken` | The access token of the Expo account. Expo refuses a request without the token when enhanced security for push is on in the Expo project. The token is a secret. | `null` |
| `ShowContent` | Sends the title and the text of the notification. | `false` |
| `HiddenTitle` | The title of a message without content, per language. A type with a `PublicTitle` shows that title. | `New notification` |
| `ChannelId` | The Android channel. Android shows no message on a channel that the app did not create. | `default` |
| `Timeout` | The timeout of one request to Expo. | 10 seconds |
| `RetryAfter` | The wait before the first retry of a request. | 1 second |

A notification goes to phones when its type has `OutboundChannel.Push` in `Channels`. The destination that
`INotificationRecipients` returns for `OutboundChannel.Push` is the owner of the tokens, such as the user id of Leo.

## Register the token of a phone

The app gets its token from `getExpoPushTokenAsync` of `expo-notifications` and sends the token each time it opens. The
app also sends an install id. The install id is a random id, such as a uuid. The app makes the install id once and
keeps the id on the phone.

**Push/RegisterPhone.cs**

```csharp
[SignedIn]
public sealed partial record RegisterPhoneCommand([Secret] string Token, string InstallId) : IResultCommand<bool>;

public sealed class RegisterPhoneHandler(INotificationService notifications, ICurrentUser user)
    : IResultCommandHandler<RegisterPhoneCommand, bool>
{
    public async Task<Result<bool>> Handle(RegisterPhoneCommand command, CancellationToken cancellationToken)
    {
        var registered = await notifications.RegisterExpoPushTokenAsync(
            user.Id.ToString(), command.Token, command.InstallId, cancellationToken);
        return registered.IsSuccess ? true : registered.Error;
    }
}
```

- A new token with the same install id replaces the old token, so one phone has one row.
- When Rhea signs in on the phone of Leo, the row moves to Rhea. Leo gets no messages on that phone.
- With row level security (RLS), Rhea may not change the row of Leo. [Row level security](#row-level-security) shows the
  handler for an application with RLS, with and without Tenancy.
- A token without the form `ExponentPushToken[...]`, `ExpoPushToken[...]` or a uuid gets the refusal code
  `Communication.PushSubscription.Invalid`. An empty install id gets the same refusal code.
- A phone that did not register for 21 days gets no messages. `CommunicationOptions.PushConfirmedWithin` changes the
  number of days.
- The app calls `UnregisterExpoPushTokenAsync(owner, token)` through your application at sign-out. The method deletes
  the row only for its owner.
- A GraphQL mutation can return the `PushSubscription` of `RegisterExpoPushTokenAsync`. The type has `id`, `installId`,
  `provider`, `createdAt` and `confirmedAt`.
- These members of `PushSubscription` have `[Bookkeeping]`: `Endpoint` (the push token), `EndpointHash`, `Owner`, `P256dh`, `Auth`,
  `TicketId`, `TicketSentAt`, `TicketCheckAt`, `LastSuccessAt`, `LastFailureAt`, `LastStatusCode` and `FailureCount`.
  `AddDDDToolkitTypes()` of `DTS.DDD.HotChocolate` leaves a member with `[Bookkeeping]` out of the schema.

## What the message holds

Expo, Apple and Google can read a push message, and the phone shows the message on the lock screen. By default the
message therefore holds a title without personal data and this data:

```json
{ "notificationId": "0197a3c2-5f0e-7c1b-9a55-2f6d0c8e4b11", "tenant": "0197a3c2-1111-7c1b-9a55-2f6d0c8e4b11" }
```

The app reads the notification from your API with this id, as the signed-in person. `tenant` is the `Tenant` that
`INotificationRecipients` returned, and is absent without a tenant.

### A title per notification type

Without a `PublicTitle` every message shows `HiddenTitle`, such as `New notification`. Override `PublicTitle` in the text of a
type to say what happened:

**Tasks/TaskAssignedText.cs**

```csharp
public sealed class TaskAssignedText(MailRenderer renderer, IStringLocalizer<TaskAssignedMail> texts)
    : RazorNotificationText<TaskAssigned, TaskAssignedMail>(renderer)
{
    // Leo sees "Repair the crane at North Coast" in the app.
    protected override string Title(TaskAssigned model, NotificationToText what) => model.TaskTitle;

    // The phone of Leo shows "You have a new task" on the lock screen.
    protected override string? PublicTitle => texts["PublicTitle"];
}
```

- `PublicTitle` gets no model, so the title holds no fact of the notification.
- The language of the recipient is the current culture, as for `Title`.
- A text without `RazorNotificationText` sets `ComposedNotification.PublicTitle`.

With `ShowContent = true` the message to a phone without keys also holds the title and the text of your `NotificationText`, cut at 200 and 800
characters.

## Encrypted details for Android

An app on Android can show the title and the text of a notification, while Expo and Google cannot read them. The app makes a pair of
keys on the phone and registers the public key. `ExpoPushTransport` encrypts the title and the text with that key. Leo sees
"Repair the crane at North Coast" on his unlocked phone.

The diagram shows which part of a message each service can read (purple: encrypted for the phone; green: the phone has the
private key; grey: the service reads the public title and the ids).

```mermaid
flowchart LR
    transport["<b>ExpoPushTransport</b><br/><small>encrypts title and text</small>"]
    expo["<b>Expo</b><br/><small>public title and ids</small>"]
    google["<b>Google</b><br/><small>public title and ids</small>"]
    phone["<b>Leo's phone</b><br/><small>decrypts title and text</small>"]
    transport --> expo --> google --> phone
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
    class transport strong
    class phone good
    class expo,google muted
```

The command takes the keys of the phone as `PushKeys`, and the handler passes them to `RegisterExpoPushTokenAsync`:

**Push/RegisterPhone.cs**

```csharp {2-3,10,12}
[SignedIn]
public sealed partial record RegisterPhoneCommand(
    [Secret] string Token, string InstallId, [Secret] PushKeys? Keys = null) : IResultCommand<bool>;

public sealed class RegisterPhoneHandler(INotificationService notifications, ICurrentUser user)
    : IResultCommandHandler<RegisterPhoneCommand, bool>
{
    public async Task<Result<bool>> Handle(RegisterPhoneCommand command, CancellationToken cancellationToken)
    {
        // Without keys the transport sends the message that "What the message holds" describes.
        var registered = await notifications.RegisterExpoPushTokenAsync(
            user.Id.ToString(), command.Token, command.InstallId, command.Keys, cancellationToken);
        return registered.IsSuccess ? true : registered.Error;
    }
}
```

| Value of `PushKeys` | What it is |
|---|---|
| `P256dh` | The public key of the phone. The key is an uncompressed point of 65 bytes on the curve P-256, in base64url without padding. |
| `Auth` | A random secret of 16 bytes, in base64url without padding. |

- Keys of another form get the refusal code `Communication.PushSubscription.Invalid`.
- A registration without keys removes the keys of the phone.
- The transport encrypts as Web Push does, with [RFC 8291](https://www.rfc-editor.org/rfc/rfc8291) and the content encoding `aes128gcm`. The field
  `encrypted` of the message holds the bytes in base64url without padding.

The message to a phone with keys has only `data`:

```json
{
  "notificationId": "0197a3c2-5f0e-7c1b-9a55-2f6d0c8e4b11",
  "tenant": "0197a3c2-1111-7c1b-9a55-2f6d0c8e4b11",
  "channelId": "default",
  "publicTitle": "You have a new task",
  "encrypted": "DGv6ra1nlYgDCS1FRnbzlwAAEABB..."
}
```

`encrypted` holds the JSON `{ "title": "...", "text": "..." }`, with a title of at most 200 and a text of at most 400 characters.
Android shows no notification for a message that has only `data`. The app needs a messaging service in native code that does this:

1. The service decrypts `encrypted` with the private key.
2. The service shows a notification with the title and the text, on the channel `channelId`.
3. The notification has a public version with `publicTitle`. Android shows the public version on the lock screen when the person hides
   sensitive content.
4. When the service cannot decrypt the message, the service shows `publicTitle`.

Register keys only from an app version that has this service. An older version shows no notification for the message. An app on an
iPhone registers without keys, because an iPhone needs a title in the message.

## Errors and retries

- When Expo returns 429 or 5xx, the transport sends the request again after about 1 and 2 seconds. After the second retry the
  delivery waits for its next attempt.
- Another error, such as `UNAUTHORIZED` for a wrong access token, fails the attempt at once. `LastError` of the delivery holds
  the code of Expo and never the token.
- `DeviceNotRegistered` means that the person removed the app or withdrew the permission. The worker deletes the row.
- The delivery is `Sent` when at least one install of the person accepted the message.
- A second attempt has the same `collapseId` and `tag`, so the second message replaces the first message
  on the phone.
- Expo refuses one request with tokens of two Expo projects, such as a test build and the released app. The transport then
  sends one request per token.

## Receipts

Expo accepts a message before Apple or Google gets the message. The receipt holds the result of the delivery by Apple or
Google. The delivery worker reads the receipt 15 minutes after the send.

- A receipt with `DeviceNotRegistered` deletes the row of the phone.
- Any other error writes a warning to the log with the code, such as `InvalidCredentials`. That code means that the credentials
  of Apple or Google in the Expo project are wrong, and no phone gets a message. Look for this warning before you
  release the app.
- Without a receipt the worker reads again each hour. The worker stops 24 hours after the send, when Expo has deleted the receipt.
- `PushSubscriptions` keeps one ticket per phone. The worker checks no receipt of a message that goes out while a ticket is
  open.
- `DeliveryStatus` stays `Sent` after an error in a receipt.

## Row level security

The table `PushSubscriptions` holds the push tokens of every person, so no signed-in person reads the table. Two kinds of
system work use the rows:

- The handler of the command registers a phone as system work. When Rhea signs in on the phone of Leo, the handler finds
  and changes the row of Leo. Without system work, the query runs as Rhea, and the row access rules hide the row of Leo.
  The insert of a second row then fails on the unique index on `InstallId`.
- The delivery worker sends to the phones, and reads the receipts of every owner in `IDeliveryWorkScope.BeginSweep`.

**Access/SystemWorkWritesEveryPushSubscription.cs**

```csharp
[RowAccess<PushSubscription>(RowOperations.All, To = [RowAccessRoles.SystemIn, RowAccessRoles.System])]
public static partial class SystemWorkWritesEveryPushSubscription
{
    public static bool Allows(PushSubscription subscription, IRowUser user) => true;
}
```

`SystemIn` lets the handler register a phone and lets the worker send a delivery in its tenant. `System` lets the worker
read the receipts with `BeginSystemBypassingRowAccess()`. Without `System` the worker writes an error to the log each
round and deletes no phone after a receipt.

Without Tenancy, take the `AccessManager` in the handler above and put `using (access.BeginSystem("notifications"))`
around the call to `RegisterExpoPushTokenAsync`. Read `user.Id` before the `using`, because the caller inside is system
work.

In an application with [Tenancy](../tenancy/overview.md), this handler replaces the handler above. The handler begins the
system work in the tenant of the caller, and the seat is the owner of the token:

**Push/RegisterPhone.cs**

```csharp {1,4,9-11,13,15}
[InTenant]
public sealed partial record RegisterPhoneCommand([Secret] string Token, string InstallId) : IResultCommand<bool>;

public sealed class RegisterPhoneHandler(INotificationService notifications, TenancyAccessManager tenancy)
    : IResultCommandHandler<RegisterPhoneCommand, bool>
{
    public async Task<Result<bool>> Handle(RegisterPhoneCommand command, CancellationToken cancellationToken)
    {
        var (tenant, seat) = (tenancy.CurrentTenant.Id, tenancy.CurrentTenant.Seat);
        using (tenancy.BeginSystemIn(tenant, scope: "notifications"))
        {
            var registered = await notifications.RegisterExpoPushTokenAsync(
                seat.ToString(), command.Token, command.InstallId, cancellationToken);
            return registered.IsSuccess ? true : registered.Error;
        }
    }
}
```

The access check of the command runs before the handler, so only a caller with a seat registers a phone. The handler
takes the owner from the caller and never from the command. The sample's module Notifications has this handler, the rules
and a test in which a seat cannot read the tokens.

## Existing tables

An application that already has `PushSubscriptions` adds a migration. The table gets the columns `Provider`, `InstallId`,
`TicketId`, `TicketSentAt` and `TicketCheckAt`, and `P256dh` and `Auth` can be null. The rows that exist get the provider
`WebPush`. [`AddWebPush`](browser-push.md) sends to browsers. One person can have a browser and a phone.
