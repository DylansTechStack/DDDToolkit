---
title: Webhooks
sidebar_label: Overview
slug: /webhooks
---

# Webhooks

The package `DylansTechStack.Pro.Webhooks` of DTS Pro has the calculations of a message between two systems: the signature of the body, the
check of a received message, the key that finds a duplicate, and the moment of the next attempt. Its namespace is `DTS.Webhooks`.

The package has no table and sends no request. Your module stores the secrets, the received messages and the sends. For example, Harbor Works
sends each new inspection to its enterprise resource planning (ERP) system, such as the system with the invoices. The ERP sends each new quay to
Harbor Works.

The signature is a hash-based message authentication code (HMAC) with SHA-256, called HMAC-SHA256 below. The sender calculates the code from the
body and a secret, and the receiver calculates the code again with the same secret. For example, a body with a changed `code` gives another
signature, so the receiver refuses the message.

The diagram shows one message from the sender to the receiver (purple: the package; green: your application's code).

```mermaid
flowchart LR
    record["<b>Your job</b><br/><small>builds the body</small>"]
    sign["<b>SignAsync</b><br/><small>HMAC-SHA256</small>"]
    retry["<b>RetrySchedule</b><br/><small>after a failure</small>"]
    verify["<b>Verify</b><br/><small>signature and age</small>"]
    key["<b>DeliveryKey</b><br/><small>finds a duplicate</small>"]
    apply["<b>Your handler</b><br/><small>saves the change</small>"]
    record --> sign --> verify --> key --> apply
    sign --> retry --> record
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    class sign,retry,verify,key strong
    class record,apply good
```

## Sign a request

**InspectionSender.cs**

```csharp
var format = new SignatureFormat { TimestampHeader = "X-Signature-Timestamp" };
await WebhookSignature.SignAsync(request, secret, format, clock.GetUtcNow(), cancellationToken);
```

- The signature is the HMAC-SHA256 of the bytes of the body. A request without a body gets no signature, and `SignAsync` returns `false`.
- With a timestamp header, the signature covers the Unix time in seconds, a full stop and the body, such as
  `1763474520.{"code":"HW-012"}`.
- Sign each attempt just before the send. The timestamp of an earlier attempt can be too old for the receiver.

| `SignatureFormat` | Default |
|---|---|
| `Header` | `X-Signature` |
| `Notation` | `PrefixedHex`, which writes `sha256=` and the hash in hexadecimal. `Hex` and `Base64` write only the hash. |
| `TimestampHeader` | `null`. The signature then covers the body only. |

## Check a received message

**ErpWebhookEndpoint.cs**

```csharp
var verdict = WebhookSignature.Verify(body, name => request.Headers[name], secrets, format, clock.GetUtcNow());
```

Read the bytes of the body before a parser reads them. Another order of the same JSON fields gives another signature.

| `SignatureVerdict` | When |
|---|---|
| `Valid` | One of the secrets gives the signature, and the timestamp is recent. |
| `Missing` | The message has no signature header. |
| `Wrong` | No secret gives the signature. |
| `TimestampMissing` | The format has a timestamp header, and the message has no Unix time in this header. |
| `TimestampExpired` | The timestamp differs from the current time by more than `maxAge`. The default is 5 minutes. |

- `secrets` can have two values while the sender changes to a new secret. `ReadAllAsync` of [Stored secrets](../stored-secrets/overview.md)
  returns both values.
- A sender that cannot sign puts a fixed key in a header. `WebhookSignature.VerifyKey` checks this key. The key signs nothing, so a person
  who reads one message can send other messages.

## Find a duplicate

A sender repeats a message when it got no response. `DeliveryKey.Of(body, deliveryId)` returns a text of 64 characters. The text comes from
the id that the sender gives the message, or from the body for a sender without an id. Store the text in a column with a unique index per
webhook, and delete old rows with a job. Your application chooses how long a row stays.

## Try a failed send again

**InspectionSender.cs**

```csharp
if (RetrySchedule.IsRetryable((int)response.StatusCode)
    && RetrySchedule.Default.NextAttemptAt(failedAttempts, now, RetrySchedule.RetryAfterOf(response, now)) is { } next)
{
    // Save the send with the moment of its next attempt.
}
```

- `RetrySchedule.Default` waits 1 minute, 5 minutes, 30 minutes, 2 hours and 12 hours. A send gets 6 attempts in about 15 hours.
- `new RetrySchedule(TimeSpan.FromMinutes(1), TimeSpan.FromHours(1))` is a schedule with 3 attempts.
- `NextAttemptAt` returns `null` after the last attempt.
- The header `Retry-After` of the receiver moves an attempt later, up to `MaxRetryAfter`. The default is 24 hours.
- `IsRetryable` is true for 408, 429 and every 5xx. Also try again when no response came.

The address of a receiver often comes from a user. [The outbound check](../outbound/overview.md) describes the check of the environment.
`PrivateNetworkGuard.CreateHandler()` refuses an address in a private network.
