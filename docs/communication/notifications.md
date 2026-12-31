---
title: Notifications
sidebar_label: Notifications
slug: /communication/notifications
---

# Notifications

Notifications are the second part of Communication. A notification is a message to one person in the application,
such as "Rhea accepted your invitation". The person sees it in the notification list. The package can also send it as
a mail, a push message or a message on a channel of your own, such as Slack, at once or in a daily, weekly or Own week
overview mail.

The classes are in `DylansTechStack.Pro.Communication`. The Entity Framework mapping, the repositories and the
registration are in `DylansTechStack.Pro.Communication.EntityFramework`.

## The pieces

The diagram shows the classes of one person (purple: the classes your application declares; green: the package's own
classes; grey: what your application implements).

```mermaid
classDiagram
    direction LR
    class Notification
    class Delivery
    class DeliveryAttempt
    class NotificationSettings
    class NotificationPreference
    class DigestSlot
    class Digest
    class PushSubscription
    class UnsubscribeToken
    class MailOptOut
    Notification --> Delivery : one per channel
    Delivery --> DeliveryAttempt : many attempts
    Delivery --> Digest : waits for at most one
    NotificationSettings --> NotificationPreference : one per type and channel
    NotificationSettings --> DigestSlot : many places
    class Notification:::strong
    class Delivery:::strong
    class NotificationSettings:::strong
    class Digest:::strong
    class DeliveryAttempt:::good
    class NotificationPreference:::good
    class DigestSlot:::good
    class PushSubscription:::good
    class UnsubscribeToken:::good
    class MailOptOut:::good
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
```

- The **catalogue** lists the notification types and their groups in code. A type has a key (`invitations.accepted`),
  a group, a class (`Decision`, `Action` or `Information`) and the channels it goes out on.
- A **notification** belongs to one recipient and one type. Its state is `Published` (unread), `Read`, `Dismissed`,
  `Superseded` or `Suppressed`.
- A **delivery** sends one notification on one channel. A failed attempt waits 2 to the power of the attempt number in
  minutes, at most 60. After 5 attempts the delivery is `Failed`.
- The **settings** of a person hold a preference for each type and channel the person changed, the times of the
  overview mails and the places of Own week.
- A **digest** is one overview mail. It collects the mail of a person that waits for the same moment.
- A **push subscription** belongs to one install of the app. An **unsubscribe token** is behind the link in the footer
  of a mail. A **mail opt-out** stops the mail of one type, or of every type, to one address.

## Declare the classes

Your application declares four classes with the package's attributes. The generator derives each from the package's
base class and writes `NotificationService`, `DeliverySender`, `AddNotifications()` for the model and
`AddNotifications<TContext>()` for the services into the project. Harbor Works sends notifications to its seats.

**Notifications/Notices.cs**

```csharp
[NotificationAggregate<NoticeId, SeatId>]
public sealed partial class Notice
{
    [OfTenant] public TenantId TenantId { get; private set; }
}

[DeliveryAggregate<NoticeDeliveryId>]
public sealed partial class NoticeDelivery
{
    [OfTenant] public TenantId TenantId { get; private set; }
}

[NotificationSettingsAggregate<NoticeSettingsId, SeatId>]
public sealed partial class NoticeSettings
{
    [OfTenant] public TenantId TenantId { get; private set; }
}

[DigestAggregate<NoticeDigestId, SeatId>]
public sealed partial class NoticeDigest
{
    [OfTenant] public TenantId TenantId { get; private set; }
}
```

Your `ICommunicationFields` implementation fills `TenantId` on each new row. The package does not know Tenancy.

## Write the catalogue

**Notifications/HarborNotifications.cs**

```csharp
public static class HarborNotifications
{
    public static NotificationCatalogue Catalogue { get; } = new(
        groups:
        [
            new NotificationGroup("people", 10),
            new NotificationGroup("reports", 20) { DefaultMail = DeliveryChoice.Daily },
        ],
        types:
        [
            new NotificationType("invitations.accepted", "people", NotificationClass.Information),
            new NotificationType("reports.approval", "reports", NotificationClass.Decision),
            new NotificationType("reports.ready", "reports", NotificationClass.Information)
            {
                Channels = [OutboundChannel.Mail, OutboundChannel.Push],
            },
            new NotificationType("account.password-changed", "people", NotificationClass.Information)
            {
                Transactional = true,
            },
        ]);
}
```

- `Channels` lists the channels besides the notification list. The default is mail.
- `DefaultChannels` lists the channels a person without a preference gets. The default is every channel of `Channels`.
- `DefaultMail` of a group sends the mail of its types in an overview for a person without a preference. Tove gets
  `reports.ready` in her daily overview until she changes it.
- A `Decision` always goes out on mail at once. A person cannot switch it off or move it to an overview.
- A `Transactional` type, such as a changed password, always goes out at once, has no unsubscribe link and ignores
  opt-outs.
- `Secret = true` on a `NotificationType` marks a type whose mail holds a secret, such as an invitation with its link.
  The default is `false`. The example in [A mail to an address](#a-mail-to-an-address) calls `AddNotificationType`
  for the type `invitations.issued` with `Secret = true`.
- `DeliverySender` marks the mail of a `Secret` type as `OutgoingMail.Secret`. The capture of a development or sandbox
  host keeps no body of a mail that carries `OutgoingMail.Secret`.

## Texts per module

The module that causes a notification registers its type, its model and its text. The people module of Harbor Works
owns `invitations.accepted`, so the text of that mail lives in the people module.

A model is a record whose constructor parameters are the facts of the notification. Rhea accepts Ada's invitation, so
the model holds Rhea's name and the link to her profile.

**People/Notifications/InvitationAccepted.cs**

```csharp
public sealed record InvitationAccepted(string InviteeName, Uri Profile, string? Message = null);

public sealed class InvitationAcceptedText : NotificationText<InvitationAccepted>
{
    protected override ValueTask<ComposedNotification> ComposeAsync(
        InvitationAccepted model, NotificationToText what, CancellationToken cancellationToken)
        => ValueTask.FromResult(new ComposedNotification(
            model.InviteeName + " accepted your invitation",
            "See the profile at " + model.Profile));
}
```

**People/PeopleModule.cs**

```csharp
services.AddNotificationGroup(new NotificationGroup("people", 10));
services.AddNotificationType<InvitationAccepted, InvitationAcceptedText>(
    new NotificationType("invitations.accepted", "people", NotificationClass.Information));
```

- `AddNotificationType` adds the type to the catalogue and sets `NotificationType.Model` to the record. The catalogue of
  `CommunicationOptions.Catalogue` and the registered types and groups form one catalogue.
- `NotificationFacts.From(model)` turns the model into facts. A `DateTimeOffset` is stored with the format `O`, and a
  number, a `Guid` or an id is stored with the invariant culture.
- `PublishAsync` refuses a notification whose facts miss a required parameter or cannot be parsed, with the refusal code
  `Communication.Notification.Fact-Invalid`. A nullable parameter, such as `Message`, or a parameter with a default value is
  optional.
- The default composer `NotificationTexts` renders each notification with the text registered for its type key. A
  notification of a type without a text fails its delivery.
- The application registers the text of the overview mail with `AddNotificationDigestText<TText>()`. That text gets the
  line of each notification on the channel `List` and puts them in one mail.
- An application that renders every type in one place registers its own `INotificationComposer<TNotification>`. That
  composer replaces `NotificationTexts`.
- The module publishes through `INotificationPublisher<TRecipientId>`. `AddNotifications` registers `NotificationService`
  as this interface, so the people module needs no reference to the module that declares `Notice`.
- A handler that reads or changes notifications of the module that declares `Notice` takes `INotificationService`.
  This interface holds every public method of `NotificationService` and extends `INotificationPublisher<TRecipientId>`.
  `AddNotifications` registers it to the same instance.

## Razor mails

The package `DylansTechStack.Pro.Communication.Razor` renders the HTML of a mail from a Razor component. It uses the
`HtmlRenderer` of ASP.NET Core and needs no MVC. The component gets the model as `Model` and the notification as
`Notification`.

**People/Notifications/InvitationAcceptedMail.razor**

```razor
<p>@Model.InviteeName accepted your invitation.</p>
<p><a href="@Model.Profile">See the profile</a></p>

@code {
    [Parameter] public InvitationAccepted Model { get; set; } = default!;
}
```

**Mail/HarborLayout.razor**

```razor
<div class="harbor">
    <header>Harbor Works</header>
    @Body
    @if (UnsubscribeToken is { } token)
    {
        <footer><a href="https://harbor.example/unsubscribe/@token">Unsubscribe</a></footer>
    }
</div>

@code {
    [Parameter] public RenderFragment? Body { get; set; }

    [Parameter] public string? UnsubscribeToken { get; set; }
}
```

**People/Notifications/InvitationAcceptedText.cs**

```csharp
public sealed class InvitationAcceptedText(MailRenderer renderer)
    : RazorNotificationText<InvitationAccepted, InvitationAcceptedMail>(renderer)
{
    protected override string Title(InvitationAccepted model, NotificationToText what)
        => model.InviteeName + " accepted your invitation";
}
```

- `services.AddRazorMails()` registers the scoped `MailRenderer`. Every module with Razor mails may call it.
- `Title` is the subject of the mail, the title of a push message and the line in the notification list. Only a mail
  renders the component.
- Razor escapes every value. A name such as `<Rhea>` reaches the mail as `&lt;Rhea&gt;`.
- The renderer makes the plain text part from the HTML. A link becomes its label with the address in brackets, for
  example `See the profile (https://harbor.example/people/leo)`. Override `Text` to write your own text.
- The module that owns the house style sets one layout with `AddRazorMails(mails => mails.Layout<HarborLayout>())`.
  The layout renders the mail of the type as `Body`, and adds the header, the footer and the unsubscribe link. It may
  declare `Recipient`, `UnsubscribeToken`, `Notification`, `Digest`, `Subject` and `Preheader`.
- `Preheader` is the preview line that a mail client shows after the subject. Override `Preheader` on the text to give
  one.
- Override `Attachments` on the text to send files with the mail, see [Files with a mail](#files-with-a-mail).
- `RazorDigestText<TComponent>` renders the overview mail from a component with the parameter `Digest`.
- A Razor component is code. Do not let a tenant edit a component.

### Files with a mail

The mail of a notification can have files. Harbor Works plans an inspection for Leo, and the mail to Leo has the appointment as a
calendar file. Leo opens the file, and the calendar app adds the inspection.

**Inspections/Notifications/InspectionPlannedText.cs**

```csharp {7-8}
public sealed class InspectionPlannedText(MailRenderer renderer)
    : RazorNotificationText<InspectionPlanned, InspectionPlannedMail>(renderer)
{
    protected override string Title(InspectionPlanned model, NotificationToText what)
        => "Inspection of " + model.Crane;

    protected override IReadOnlyList<MailAttachment> Attachments(InspectionPlanned model, NotificationToText what)
        => [new("appointment.ics", "text/calendar", Encoding.UTF8.GetBytes(InspectionCalendar.Write(model)))];
}
```

- `InspectionCalendar.Write` is code of the application. The method writes the appointment as iCalendar text (RFC 5545).
- `Attachments` runs for a mail only. A push message and the line in the notification list have no files.
- The language of the recipient is the current culture while `Attachments` runs, so the file name can come from a resource file.
- The delivery worker calls `Attachments` when the mail goes out. The database stores the facts of the notification and no file.
- An overview mail has no files of the notifications in the overview.
- A notification text that does not derive from `RazorNotificationText` sets `ComposedNotification.Attachments`.
- The transport of the application adds the files to the message, see [Write a transport](overview.md#write-a-transport).

### Texts of a Razor mail per language

For a mail in more than one language, you write the sentences in resource files next to the component. The component
sets the order of the blocks once, and every language uses that order. The diagram shows which parts make one mail.
Purple is the component of the mail, green is the result, and grey marks the other files of the application.

```mermaid
flowchart LR
    text["<b>InvitationAcceptedText</b><br/><small>subject and preheader</small>"] --> mail
    model["<b>InvitationAccepted</b><br/><small>the values</small>"] --> mail
    resx["<b>.resx and .nl.resx</b><br/><small>the sentences</small>"] --> mail
    mail["<b>InvitationAcceptedMail</b><br/><small>the order of the blocks</small>"] --> layout["<b>HarborLayout</b><br/><small>header and footer</small>"]
    layout --> html["HTML part"]
    layout --> plain["Plain text part"]
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
    class mail strong
    class html,plain good
    class text,model,resx,layout muted
```

| Key | `InvitationAcceptedMail.resx` | `InvitationAcceptedMail.nl.resx` |
|---|---|---|
| `Subject` | {invitee} accepted your invitation | {invitee} heeft uw uitnodiging geaccepteerd |
| `Intro` | {invitee} now works with you in {unit}. | In {unit} werkt {invitee} nu met u samen. |
| `Profile` | See the profile | Bekijk het profiel |
| `Open.One` | You have 1 open invitation. | U heeft 1 open uitnodiging. |
| `Open.Other` | You have {count} open invitations. | U heeft {count} open uitnodigingen. |

The component injects `IStringLocalizer<InvitationAcceptedMail>` of .NET as `T`. `AddRazorMails` registers this
interface. `T["Intro"]` reads the sentence with the key `Intro` in the language of the recipient.

A sentence has placeholders between braces, such as `{invitee}`. Three methods of `DTS.Communication.Razor` read and
fill a sentence:

- `With` fills the placeholders and returns HTML. For Leo, `Intro` gives "Leo now works with you in North." A value can
  be a `RenderFragment`, a piece of markup such as a name in bold.
- `ToText` fills the placeholders and returns a `string`, for a subject or a preheader.
- `Plural` picks the key by a number. `Plural("Open", 1)` reads `Open.One`, and `Plural("Open", 3)` reads `Open.Other`.

The record gets two more facts, the unit and the number of open invitations.

**People/Notifications/InvitationAccepted.cs**

```csharp {2}
public sealed record InvitationAccepted(
    string InviteeName, Uri Profile, string Unit, int OpenInvitations, string? Message = null);
```

**People/Notifications/InvitationAcceptedMail.razor**

```razor {1-2,4-6,11}
@using Microsoft.Extensions.Localization
@inject IStringLocalizer<InvitationAcceptedMail> T

<p>@T["Intro"].With(("invitee", Bold(Model.InviteeName)), ("unit", Model.Unit))</p>
<p><a href="@Model.Profile">@T["Profile"]</a></p>
<p>@T.Plural("Open", Model.OpenInvitations).With(("count", Model.OpenInvitations))</p>

@code {
    [Parameter] public InvitationAccepted Model { get; set; } = default!;

    private static RenderFragment Bold(string text) => @<strong>@text</strong>;
}
```

**People/Notifications/InvitationAcceptedText.cs**

```csharp {1,5}
public sealed class InvitationAcceptedText(MailRenderer renderer, IStringLocalizer<InvitationAcceptedMail> texts)
    : RazorNotificationText<InvitationAccepted, InvitationAcceptedMail>(renderer)
{
    protected override string Title(InvitationAccepted model, NotificationToText what)
        => texts["Subject"].ToText(("invitee", model.InviteeName));
}
```

- `RazorNotificationText` and `RazorDigestText` set the current culture to `NotificationRecipient.Language` while they
  render. The localizer reads the sentence in that language, and `ToString("d MMMM")` writes the month in it. For
  a language without a resource file, the localizer reads the neutral file.
- `With` escapes every value that is no `RenderFragment`.
- `With` and `ToText` throw an `InvalidOperationException` when the key is missing or when a placeholder has no value.
  `@T["Open"]` without `With` shows the key when the key is missing.
- `Plural` reads the key that ends in `.One` for 1 and the key that ends in `.Other` for every other number. For a
  language with more plural forms, such as Polish, the component picks the key itself, for example with an `@if` on the
  number.
- `MailTranslations` checks that every language has every key, with the same placeholders:

```csharp
[Fact]
public void Every_language_has_every_mail_text()
    => MailTranslations.Check("en", "nl").In(typeof(InvitationAcceptedMail).Assembly).Verify();
```

The first language is the language of the neutral files. The check reads every resource file of the assembly.

### Outlook and the plain text part

Classic Outlook for Windows renders a mail with Word and reads conditional comments such as `<!--[if mso]>`. Razor
leaves an HTML comment out of the output, so `DTS.Communication.Razor` has components that write the comments:

- `<Outlook>` shows its content only in classic Outlook for Windows. The plain text part leaves the content out.
- `<NotOutlook>` shows its content in every other mail client.
- `<HtmlOnly>` marks content that the plain text part leaves out, such as a hidden preheader or a header with a logo.

Word draws no rounded corners. This button is a table cell with a colour in classic Outlook, and a rounded link in every
other mail client:

```razor
<Outlook>
    <table><tr><td bgcolor="#5b2ec9"><a href="@Url">@Label</a></td></tr></table>
</Outlook>
<NotOutlook>
    <a style="background-color:#5b2ec9;border-radius:8px;" href="@Url">@Label</a>
</NotOutlook>
```

## Mail templates

A mail template is text with placeholders in a small markdown dialect. `TemplateNotificationText<TModel>` renders it
into the house style of the application. Use it instead of a Razor component when the texts of a type should be data,
such as texts copied from an existing product or texts that a tenant may later change.

**People/Notifications/InvitationAcceptedText.cs**

```csharp
public sealed class InvitationAcceptedText(IMailFrame frame) : TemplateNotificationText<InvitationAccepted>(frame)
{
    protected override MailTemplate? TemplateFor(OutboundChannel channel, string language)
        => channel != OutboundChannel.Mail ? null : language switch
        {
            "en" => new MailTemplate(
                "{{invitee_name}} accepted your invitation",
                null,
                """
                **{{invitee_name}}** accepted your invitation to {{tenant_name}}.

                [See the profile]({{profile}})
                """),
            _ => null,
        };
}
```

- `TemplateFor` returns the template of one channel in one language. A channel without a template takes the mail
  template. The subject becomes the title, and the body becomes the plain text.
- The language is the two-letter name of the recipient's language. Without a template in that language the text takes
  `FallbackLanguage`, which is `en` by default.
- `Values` gives each property of the model as a placeholder in snake case. `InviteeName` becomes `{{invitee_name}}`.
  A `DateTimeOffset` shows in the recipient's time zone with the format `f` of the language.
- `{{recipient_name?}}` reads `NotificationRecipient.Name`, which the application's `INotificationRecipients` sets.
  A template writes "Hello {{recipient_name?}},", and a recipient without a name gets "Hello,".
- `UnknownPlaceholders(sample, recipient, channels, languages)` lists the placeholders that the model does not fill.
  A test asserts that the list is empty.
- `TemplateDigestText` renders the overview mail from a template with the placeholder `{{count}}` and the block
  `{{sections}}`.

The dialect has these blocks. Every value is escaped before it reaches the HTML.

| Text | Block |
|---|---|
| `{{name}}` | A required value. A missing value throws `MailTemplateException`. |
| `{{name?}}` | An optional value. A missing value removes the placeholder and one space before it. |
| `# Heading` | A heading. |
| `**bold**`, `[label](url)` inside a paragraph | Bold text and an inline link. |
| A line with only `[label](url)` | The button of the mail. |
| A line with only `<url>` | A copyable link. A paragraph above it that ends in a colon is its label. |
| `---` | A divider. |
| Lines that start with `>` | Small print. |
| Lines that start with `- ` | A checklist. An empty item is left out. |
| `{{sections}}` | Groups of links, such as the lines of an overview mail. |
| `{{groups}}` inside a paragraph | Links joined as "A, B and C". |

A link renders only for an `http` or `https` address. Any other address renders as text.

### The frame of a template mail

The module that owns the house style implements `IMailFrame` once. `MarkupAsync` returns the `IMailBlockMarkup` of
the mail: the HTML of each block, with the tables and inline styles that mail clients render and the colours of the
sending tenant. `FrameAsync` puts the rendered rows inside the header and the footer. `RazorMailFrame<TFrame>` in the
Razor package renders the frame from a component with the parameters `Body` and `Mail`.

**Mail/HarborMailFrame.cs**

```csharp
public sealed class HarborMailFrame(MailRenderer renderer) : RazorMailFrame<HarborFrame>(renderer)
{
    public override ValueTask<IMailBlockMarkup> MarkupAsync(MailToFrame mail, CancellationToken cancellationToken)
        => ValueTask.FromResult<IMailBlockMarkup>(new HarborMarkup());

    protected override string TextFooter(MailToFrame mail)
        => "Questions? Mail support@harbor.example.";
}
```

- `MailToFrame` holds the subject, the preview line, the language of the template that rendered, the recipient and
  the unsubscribe token. The footer follows that language.
- Register the frame with `services.AddScoped<IMailFrame, HarborMailFrame>()`.

## Register the services

**Program.cs**

```csharp
builder.Services.AddCommunication(mail => mail.From = "noreply@harbor.example");
builder.Services.AddNotifications<HarborContext>(options => options.Catalogue = HarborNotifications.Catalogue);
builder.Services.AddScoped<IMailTransport, SmtpMailTransport>();
builder.Services.AddScoped<INotificationRecipients<SeatId>, SeatRecipients>();
builder.Services.AddNotificationDigestText<HarborOverviewText>();
```

Your context calls `modelBuilder.AddNotifications()` in `OnModelCreating`. The mapping writes these tables:
`Notifications`, `Deliveries`, `DeliveryAttempts`, `NotificationSettings`, `NotificationPreferences`, `DigestSlots`,
`Digests`, `MailOptOuts`, `UnsubscribeTokens` and `PushSubscriptions`.

Your application implements these interfaces:

| Interface | What it does | Required |
|---|---|---|
| `INotificationRecipients<TRecipientId>` | Returns the language, the time zone, the tenant and the destination of each channel of a recipient. | Yes |
| `INotificationText` | Renders the title and the text of one type. The module of the type registers it with `AddNotificationType`. | One per type |
| `INotificationDigestText` | Renders an overview mail around the lines of its notifications. | For overview mails |
| `INotificationComposer<TNotification>` | Renders every type in one place. It replaces the default `NotificationTexts`. | No |
| `IMailTransport` | Sends a mail. | For mail |
| `IPushTransport` | Sends a push message to a browser. `AddWebPush` registers the transport for [browsers](browser-push.md), and `AddExpoPush` sends to [phones](phone-push.md). | For push to browsers |
| `INotificationTransport` | Sends on a channel of your own, such as Slack. | For that channel |
| `INotificationGate<TRecipientId>` | Refuses a type for a recipient, such as a module the tenant did not buy. | No |
| `ICommunicationFields<...>` | Fills your own fields, such as `TenantId`, on new rows. | No |
| `IDeliveryWorkScope<TDelivery, TDigest>` | Begins the worker's work in your access model. | With row level security |

## Publish a notification

Your handler publishes after the work it reports. `PublishAsync` writes the notifications and their deliveries in one
save.

**Invitations/AcceptInvitation.cs**

```csharp
await notifications.PublishAsync(
    new NotificationToPublish<SeatId>("invitations.accepted", [invitation.InvitedBy])
    {
        Actor = rhea,
        Subject = new NotificationSubject("invitation", invitation.Id.Value),
        Facts = NotificationFacts.From(new InvitationAccepted("Rhea", rheaProfile, "North", 2)),
    },
    cancellationToken);
```

- The type decides the channels. A preference of the recipient can switch a channel on or off, or move the mail to an
  overview.
- The actor gets no notification, unless the type sets `NotifiesActor`.
- A `DedupeKey` supersedes the listed notification of the recipient with the same key.
- `RetractAsync(subject, typeKeys, reasonKey, keep, by)` supersedes the notifications about a subject when the work is
  done, such as an approval that Leo already gave. Their deliveries that have not gone out are cancelled.
- `RetractKindAsync(subjectKind, typeKeys, reasonKey, keep, by)` supersedes the notifications about every subject of one kind. Use the
  method when your handler does not know the ids of the subjects. For example, a handler publishes a notification about a safety notice to
  the members of each unit, with the subject `new NotificationSubject($"safety-notice:{notice.Id.Value}", unit.Value)`. Ada withdraws the
  notice. One call to `RetractKindAsync` with the kind `$"safety-notice:{notice.Id.Value}"` retracts the notifications about North, North
  Coast and South Bay.
- `DueAt` holds the deadline of the work, for example the last day of an inspection. The list of the recipient can then show that
  the work is late. The property is `null` for a notification without a deadline.
- `ChangeDueAtAsync(subject, typeKeys, dueAt)` changes the deadline of the listed notifications about a subject. The recipients
  get no new notification and no new mail.

### A mail to an address

A person without a mail destination, such as Tove before she accepts her invitation, gets a mail through
`ToAddress`. The notification belongs to one recipient, here the seat that `IssueAsync` created for Tove. The mail goes
to the address in `ToAddress`, in the language of `ToAddress`.

The invitation mail holds the link with the invitation token. `PublishAsync` stores the facts as text in the table
`Notifications`. The facts record `InvitationMail` therefore holds the encrypted token. The Tenancy event `InvitationIssued` carries this encrypted token in
`ProtectedToken`. The text class calls `IInvitationTokenProtector.Unprotect` to read the token back when it composes the
mail.

`[Secret]` on `ProtectedToken` makes the `ToString()` of the record print `***` for the token.

**Invitations/InvitationMail.cs**

```csharp
public sealed partial record InvitationMail([Secret] string ProtectedToken, string TenantName);

public sealed class InvitationMailText(IInvitationTokenProtector tokens) : NotificationText<InvitationMail>
{
    protected override ValueTask<ComposedNotification> ComposeAsync(
        InvitationMail model, NotificationToText what, CancellationToken cancellationToken)
    {
        var token = tokens.Unprotect(model.ProtectedToken);
        var link = "https://harbor.example/invitations/accept#" + token;
        return ValueTask.FromResult(new ComposedNotification(
            "Join " + model.TenantName,
            "Accept the invitation at " + link));
    }
}
```

**Invitations/InvitationsModule.cs**

```csharp
services.AddNotificationType<InvitationMail, InvitationMailText>(
    new NotificationType("invitations.issued", "people", NotificationClass.Information) { Secret = true });
```

`NotificationAddress` holds the address and the language. Its property `Tenant` names the tenant of the mail. The
outbound check and the mail frame read `Tenant`, because `INotificationRecipients` has no
mail destination for the invited seat yet.

The handler of the Tenancy event `InvitationIssued` publishes the mail. In the example, `toveSeat` is the seat in the
event, `invitation` is the invitation of the event and `tenant` is the tenant of the event.

**Invitations/MailInvitation.cs**

```csharp
await notifications.PublishAsync(
    new NotificationToPublish<SeatId>("invitations.issued", [toveSeat])
    {
        Subject = new NotificationSubject("invitation", invitation.Id.Value),
        Facts = NotificationFacts.From(new InvitationMail(issued.ProtectedToken, "Harbor Works")),
        ToAddress = new NotificationAddress("tove@harbor.example", CultureInfo.GetCultureInfo("nl")) { Tenant = tenant.ToString() },
        DedupeKey = "invitations.issued:" + invitation.Id.Value,
    },
    cancellationToken);
```

- `issued` is the `InvitationIssued` event. `issued.ProtectedToken` is the encrypted token.
- `PublishAsync` writes one delivery on mail, due at once. The preferences and the overview mails of the recipient do
  not apply.
- `PublishAsync` refuses an address together with more than one recipient with `ValueInvalid("toAddress")`.
- The delivery worker reads no destination from `INotificationRecipients` for a notification with `ToAddress`. The composer gets
  a `NotificationRecipient` with the address, the language and `Tenant` of `ToAddress`.
- The table `Notifications` keeps the address in the column `ToAddress`, the language in `ToLanguage` and the tenant in
  `ToTenant`.
- Put no plain token in a fact. Store the encrypted token, as `InvitationMail.ProtectedToken` does.

## The notification list

`ListAsync(recipient, page)` returns a page of the listed notifications, newest first. `CountUnreadAsync` returns the
number of unread ones. `MarkReadAsync`, `MarkReadBeforeAsync`, `DismissAsync` and `WithdrawAsync` change them. Each method takes the
recipient and finds only the recipient's own notifications. `ReadAt` holds the last time that `MarkReadAsync` marked the
notification as read.

`new NotificationPage(WithRetracted: true)` also returns the notifications that `RetractAsync` superseded. The list can then
show Tove that Leo approved the invitation, with the reason in `SupersededReasonKey` and the person in `SupersededBy`. The
page leaves out a notification that a newer notification with the same `DedupeKey` replaced. `UnreadOnly` leaves out every
retracted notification.

### A notification for the wrong person

Rhea gets a mail that asks Rhea to decide about a form of Leo, but Tove decides about such forms. `WithdrawAsync` takes the
notification of Rhea back, and the other recipients keep theirs. The diagram shows what one call changes (purple: the call;
green: what stays; red: what the call stops).

```mermaid
flowchart LR
    call["<b>WithdrawAsync</b><br/><small>Rhea, not-for-me</small>"]:::strong
    rhea["<b>Notification of Rhea</b><br/><small>Superseded</small>"]:::bad
    open["<b>Push that still waits</b><br/><small>Cancelled</small>"]:::bad
    tove["<b>Notification of Tove</b><br/><small>Published</small>"]:::good
    call --> rhea --> open
    call ~~~ tove
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef bad fill:#c93c3c24,stroke:#c93c3c
```

The notification has the property `ActorId`. The property holds the `Actor` that the publisher gave to `PublishAsync`, here the seat of
Leo, who sent the form. The value is `null` when the publisher gave no `Actor`. In the handler below, `command.Notification` is the id of the
notification and `current.Seat` is the seat of Rhea.

**Forms/WithdrawFormNotification.cs**

```csharp
var withdrawn = await notifications.WithdrawAsync(current.Seat, command.Notification, "not-for-me", cancellationToken);
if (withdrawn.IsSuccess && withdrawn.Value.ActorId is { } leo)
{
    // Tell Leo that the request reached the wrong person.
}
```

- The third argument is the reason. `SupersededReasonKey` stores the reason, and `SupersededBy` stores the recipient.
- `WithdrawAsync` returns `Communication.Notification.NotFound` for a notification of another recipient.
- `WithdrawAsync` does not change the state of a notification that is already superseded, dismissed or suppressed. The method still cancels
  the open deliveries of that notification.
- The text of a mail reads the id of the notification from `NotificationToText.NotificationId`. Protect the id before you put the id
  in a link, for example with ASP.NET Core Data Protection. Whoever opens the link needs no sign-in.

## Deliveries about a subject

`ICommunicationRepositories.ListDeliveriesAboutAsync(subjectKind, subjectIds, typeKeys)` returns the deliveries of the
notifications with a type in `typeKeys` about the subjects in `subjectIds`. The method reads only notifications that are
published or read. Each row holds the delivery and its notification. The rows come oldest first. One statement reads the
deliveries of all subjects in the list. A DataLoader that shows the mail status of each invitation on a page calls the
method once for the invitations of the batch. In the example, `communication` is the injected
`ICommunicationRepositories` and `invitationIds` holds the ids of the invitations in the batch. The rows come oldest
first, so the last row of an invitation is its newest delivery.

**Invitations/InvitationMailStatus.cs**

```csharp
var rows = await communication.ListDeliveriesAboutAsync("invitation", invitationIds, ["invitations.issued"], cancellationToken);
var newest = rows
    .GroupBy(row => row.Notification.SubjectId!.Value)
    .ToDictionary(group => group.Key, group => group.Last().Delivery);
```

## The delivery worker

The delivery worker is a hosted service. Every `PollInterval` (10 seconds by default) it reads at most `BatchSize`
(50) due deliveries and due overviews, and sends each in a scope of its own.

- A claim saves the delivery with its version, so two hosts never send the same attempt.
- A host that stops claims no more deliveries. The attempt that already runs gets 10 seconds to send its message and to save the
  result. A delivery whose attempt did not finish is due again after `ClaimFor` (5 minutes by default).
- The worker asks the [outbound check](../outbound/overview.md) for every message. A sandbox captures the message.
- A notification that left the list before its delivery went out cancels the delivery.
- The error that a delivery keeps never holds the address of the recipient.

An application with row level security registers `IDeliveryWorkScope`. It begins `BeginSystemBypassingRowAccess()`
for the read of the due rows and `BeginSystemIn(tenant, scope: "communication")` for each send.

## Preferences

`SetPreferenceAsync(recipient, typeKey, channel, choice)` stores a `DeliveryChoice`:

| Choice | What happens |
|---|---|
| `DeliveryChoice.Immediate` | The notification goes out on the channel when it is published. |
| `DeliveryChoice.Daily` | The mail waits for the daily overview. |
| `DeliveryChoice.Weekly` | The mail waits for the weekly overview. |
| `DeliveryChoice.Off` | The notification stays in the notification list only. |

An overview is mail only. A change also moves the mail that waits for an overview. Off cancels it, another window takes
it along, and at once leaves it in its overview.

## Overview mails

A mail that waits for an overview is a delivery with the status `Batched`. One open overview exists for each person and
window. At its moment the worker counts its notifications again. A notification that is read or no longer listed drops
out, and an overview with nothing left is cancelled. The worker renders one mail with `ComposeDigestAsync`.

- The settings hold `DailyAt` (07:00 by default) and `WeeklyDay` (Monday by default). `SetDigestScheduleAsync`
  changes them and moves the open overviews.
- The times are whole quarter hours, such as 07:00 or 07:15. `SetDigestScheduleAsync` refuses 07:10 with
  `Communication.NotificationSettings.Time-NotAQuarterHour`.
- The moments are wall-clock times in `NotificationRecipient.TimeZone`. Rhea in Amsterdam keeps 07:00 after the switch
  to summer time.
- The unsubscribe link of an overview switches the mail of each type in it off, as preferences of the person.

## Own week

Own week is a grid of 7 days by 3 dayparts: morning (07:00), midday (12:30) and end of the day (17:00). Leo switches it
on with `SetOwnWeekAsync` and places `reports.ready` on Monday and Wednesday morning with `SetWeekPlacesAsync`.

- A mail of a type in the daily or weekly overview then waits for the next place of its type.
- Two types with the same moment share one overview mail.
- A type without places takes every morning when its preference is daily, and the morning of `WeeklyDay` when it is
  weekly.
- `SetDaypartTimesAsync` changes the three times. The morning comes before midday, and midday before the end of the day.
- Switching Own week off keeps the places. The waiting mail moves to the daily or weekly overview.

## Unsubscribe

The worker makes an unsubscribe token for each mail of a type that the person may switch off, and passes the token to the
composer as `UnsubscribeToken`. The table `UnsubscribeTokens` stores only a SHA-256 hash of the token. The footer of the mail
links to a page of your application, such as `https://harbor.example/unsubscribe/<token>`.

The diagram shows what `UnsubscribeAsync(token, everyType: false)` writes. Purple is the call, green is what the call stores,
and grey is the link that changes nothing.

```mermaid
flowchart LR
    call["<b>UnsubscribeAsync</b><br/><small>token of the mail</small>"]:::strong
    call -->|mail to Ada| type["<b>Preferences of Ada</b><br/><small>the type is off on every channel</small>"]:::good
    call -->|overview mail to Ada| digest["<b>Preferences of Ada</b><br/><small>the mail of each type in it is off</small>"]:::good
    call -->|mail to an address| optout["<b>MailOptOut</b><br/><small>the address gets no mail of the type</small>"]:::good
    call -->|deleted overview| none["<b>No change</b>"]:::muted
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
```

The page behind the link reads the link first and changes the preferences when the person presses the button. A mail scanner
that opens every link then switches nothing off:

```csharp
app.MapGet("/unsubscribe/{token}", async (string token, INotificationService notifications, CancellationToken ct) =>
{
    var link = await notifications.UnsubscribeLinkAsync(token, ct);
    return link.IsSuccess
        ? Results.Ok(new { link.Value.TypeKey, link.Value.ChangesPreferences, link.Value.AlreadyOff })
        : Results.NotFound();
}).AllowAnonymous();

app.MapPost("/unsubscribe/{token}", async (string token, bool everyType, INotificationService notifications, CancellationToken ct) =>
    (await notifications.UnsubscribeAsync(token, everyType, ct)).IsSuccess
        ? Results.NoContent()
        : Results.NotFound()).AllowAnonymous();
```

`UnsubscribeLinkAsync` returns an `UnsubscribeLink` and changes nothing. The properties are:

- `TypeKey` is the type of the mail, such as `reports.ready`. It is `null` for an overview mail.
- `Delivery` is the delivery that sent the mail. Your page can read a column of your class from it, such as the tenant.
- `Digest` is the overview mail, for the link of an overview mail.
- `ChangesPreferences` is `true` when `UnsubscribeAsync` writes preferences of a person.
- `AlreadyOff` is `true` when `UnsubscribeAsync(token, everyType: false)` would change nothing.

`UnsubscribeAsync` does the following per kind of mail:

- For a mail to Ada, `UnsubscribeAsync` writes a preference of Ada for each channel of the type, with the choice
  `DeliveryChoice.Off`. The settings of Ada show the choice.
- For an overview mail, `UnsubscribeAsync` switches off the mail of each type in the overview. The other channels stay on.
- For a mail to `ToAddress`, such as an invitation, `UnsubscribeAsync` stores a `MailOptOut` for the address. The same
  happens for a delivery that was deleted.
- With `everyType: true`, `UnsubscribeAsync` switches off every type that Ada may switch off, on every channel.
  The link of an overview mail then also switches off every type on every channel. For a mail to `ToAddress`,
  `UnsubscribeAsync` stores an opt-out for every type.

A token has no tenant, so `UnsubscribeLinkAsync` and `UnsubscribeAsync` read the rows of every tenant to find the delivery. An
application with row level security calls both methods in `BeginSystemBypassingRowAccess()`. The methods change the settings in the scope of
`IDeliveryWorkScope.BeginFor` or `BeginForDigest`.

## Push registration

- `RegisterPushSubscriptionAsync(owner, endpoint, p256dh, auth)` registers a browser each time the app opens. A
  subscription is live for 21 days after its last registration. A push service that answers 404 or 410 deletes it.
  [Push messages to browsers](browser-push.md) covers the package that sends to browsers.
- `RegisterExpoPushTokenAsync(owner, token, installId)` registers an app on a phone. [Push messages to phones](phone-push.md)
  covers the package that sends to phones.
