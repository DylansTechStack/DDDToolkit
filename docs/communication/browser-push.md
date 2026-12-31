---
title: Push messages to browsers
sidebar_label: Push to browsers
slug: /communication/browser-push
---

# Push messages to browsers

`DylansTechStack.Pro.Communication.WebPush` sends the push messages of [Notifications](notifications.md) to browsers with Web Push. Leo
sees a notification on his laptop when Ada moves his inspection, also when the web app is closed. The browser itself has to run. On an
iPhone and an iPad, Web Push works only in a web app that the person added to the Home Screen.

| The package does | Your application does |
|---|---|
| Encrypts each message for the browser ([RFC 8291](https://www.rfc-editor.org/rfc/rfc8291)). | Asks the person for permission and calls `pushManager.subscribe`. |
| Signs each request with your key pair, so the push service knows your application ([RFC 8292](https://www.rfc-editor.org/rfc/rfc8292)). | Makes the key pair once and keeps the private key as a secret. |
| Refuses an endpoint inside a private network. | Has an endpoint or a mutation that receives the subscription of the signed-in person. |
| Returns the answer of the push service, so the delivery worker deletes a subscription that is gone. | Shows the notification in the service worker, and opens it when the person clicks. |

The diagram shows the path of one message (purple: the package; green: your application; grey: a service that cannot read the message).

```mermaid
flowchart LR
    worker["<b>Delivery worker</b><br/><small>calls IOutboundPolicy</small>"]
    transport["<b>WebPushTransport</b><br/><small>encrypts and signs</small>"]
    service["<b>Push service</b><br/><small>Google, Mozilla or Apple</small>"]
    browser["<b>Leo's browser</b><br/><small>the service worker shows the message</small>"]
    worker --> transport --> service --> browser
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
    class worker,transport strong
    class browser good
    class service muted
```

## Register the package

Voluntary Application Server Identification (VAPID) is the standard with which an application identifies itself to a push service, such as
the one of Google. The application signs each request with the private key of a key pair, and the browser subscribes with the public key.

Make the key pair once, for example with `npx web-push generate-vapid-keys`. A subscription belongs to one key pair. A new key pair ends
every subscription, and each person then has to subscribe again.

**Program.cs**

```csharp
builder.Services.AddNotifications<HarborContext>(options => options.Catalogue = HarborNotifications.Catalogue);
builder.Services.AddWebPush(push =>
{
    push.PublicKey = builder.Configuration["Communication:WebPush:PublicKey"]!;
    push.PrivateKey = builder.Configuration["Communication:WebPush:PrivateKey"]!;
    push.Subject = "mailto:support@harbor.example";
});
```

| Option | What it does | Default |
|---|---|---|
| `PublicKey` | The public VAPID key, base64url without padding. The browser needs the same key. | None. `AddWebPush` throws without the key. |
| `PrivateKey` | The private VAPID key, base64url without padding. The key is a secret. | None. `AddWebPush` throws without the key. |
| `Subject` | A `mailto:` address or an https URL, with which a push service reaches you. | None. `AddWebPush` throws without the contact. |
| `TimeToLive` | How long the push service keeps a message for a browser that is offline. | 4 hours |
| `Timeout` | The timeout of one request to a push service. | 10 seconds |

`AddWebPush` and [`AddExpoPush`](phone-push.md) work next to each other. A notification then goes to the browsers and the phones of the
person.

## Register a browser

The web app subscribes after a click of the person, because a browser refuses the question for permission without a click. The web app sends
the subscription again each time it opens.

**push.ts**

```ts
const registration = await navigator.serviceWorker.ready;
const subscription = await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: publicKey });
const { endpoint, keys } = subscription.toJSON();
await registerBrowser({ endpoint, publicKey: keys.p256dh, auth: keys.auth });
```

**Push/RegisterBrowser.cs**

```csharp
[SignedIn]
public sealed partial record RegisterBrowserCommand([Secret] string Endpoint, [Secret] PushKeys Keys) : IResultCommand<bool>;

public sealed class RegisterBrowserHandler(INotificationService notifications, ICurrentUser user)
    : IResultCommandHandler<RegisterBrowserCommand, bool>
{
    public async Task<Result<bool>> Handle(RegisterBrowserCommand command, CancellationToken cancellationToken)
    {
        var registered = await notifications.RegisterPushSubscriptionAsync(
            user.Id.ToString(), command.Endpoint, command.Keys.P256dh, command.Keys.Auth, cancellationToken);
        return registered.IsSuccess ? true : registered.Error;
    }
}
```

- An endpoint that is no https URL gets the refusal code `Communication.PushSubscription.Invalid`.
- A browser that did not register for 21 days gets no messages. `CommunicationOptions.PushConfirmedWithin` changes the number of days.
- `UnregisterPushSubscriptionAsync(owner, endpoint)` deletes the subscription at sign-out.
- With row level security (RLS), put `RegisterPushSubscriptionAsync` inside `tenancy.BeginSystemIn(tenant, scope: "notifications")`, or
  inside `access.BeginSystem("notifications")` without Tenancy. [Row level security](phone-push.md#row-level-security) shows such a handler
  for a phone. The rule on that page also covers the rows of browsers.

## Show the message

The message is JSON. `tenant`, `text` and `publicTitle` are absent when the notification does not have them:

```json
{
  "title": "Repair the crane at North Coast",
  "publicTitle": "You have a new task",
  "text": "Ada moved your inspection to Friday.",
  "notificationId": "0197a3c2-5f0e-7c1b-9a55-2f6d0c8e4b11",
  "tenant": "0197a3c2-1111-7c1b-9a55-2f6d0c8e4b11",
  "language": "en"
}
```

The transport cuts each title at 200 and the text at 800 characters, because a push service accepts at most 4096 bytes.

**sw.ts**

```ts
self.addEventListener('push', (event) => {
  const message = event.data.json();
  event.waitUntil(
    self.registration.showNotification(message.title, { body: message.text, lang: message.language, tag: message.notificationId, data: message }),
  );
});
```

A browser does not know whether the device is locked. Show `publicTitle`, the `PublicTitle` of the type, without the text when a lock
screen may not show names.

Show a notification for each message. Safari ends the subscription of a service worker that shows no notification, and Chrome shows a
notification with a general text.

## Errors

- The answers 404 and 410 mean that the subscription is gone. The delivery worker deletes the row.
- Another answer, such as 403 for a wrong key pair, fails the attempt and keeps the row. `LastError` of the delivery holds the status and
  never the endpoint.
- The browser of the person sends the endpoint, so a person can send any URL. The transport resolves the name of the endpoint and refuses
  an address inside a private network, such as `10.0.0.0/8` and `169.254.169.254`. The transport follows no redirect and uses no proxy.
- The registration of the `HttpClient` removes the log messages of the requests, because the endpoint is a secret.

The sample's module Notifications has the mutation `browserRegister`, and a test in which Leo gets an encrypted message.
