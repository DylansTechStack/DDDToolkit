---
title: Document conversion
sidebar_label: Overview
slug: /document-conversion
---

# Document conversion

`IDocumentConverter` converts a Word document to a PDF. The package is `DylansTechStack.Pro.DocumentConversion`, and its
namespace is `DTS.DocumentConversion`. The provider is [Gotenberg](https://gotenberg.dev), a container with LibreOffice. The
package has no table and references no supporting domain.

The diagram shows one conversion. Purple: the package; green: the code of the application; grey: outside the application.

```mermaid
flowchart LR
    handler["<b>Handler</b><br/><small>report.docx</small>"] --> converter["<b>IDocumentConverter</b><br/><small>checks the size</small>"]
    converter --> gotenberg["<b>Gotenberg</b><br/><small>LibreOffice</small>"]
    gotenberg --> pdf["<b>ConvertedDocument</b><br/><small>PDF</small>"]
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
    class converter,pdf strong
    class handler good
    class gotenberg muted
```

## Register the converter

**Program.cs**

```csharp
services.AddDocumentConversion();
if (configuration["Gotenberg:Url"] is { Length: > 0 } url)
{
    services.AddGotenbergConversion(
        new GotenbergOptions { Url = url, Username = configuration["Gotenberg:Username"] },
        password: configuration["Gotenberg:Password"]);
}
```

- A host without the setting has no provider. Every call then returns `DocumentConversion.Converter.NotConfigured`.
- `AddGotenbergConversion` checks the address, the time and the credentials at start-up.
- An application with another converter registers its `IDocumentConverter` before `AddDocumentConversion`.

| Option | Default | What it does |
|---|---|---|
| `DocumentConversionOptions.MaxBytes` | 20 MB | The largest document. A larger document is not sent. |
| `GotenbergOptions.Url` | none | The address of Gotenberg, such as `http://gotenberg:3000`. |
| `GotenbergOptions.Username` | none | The user name when Gotenberg runs with `--api-enable-basic-auth`. |
| `GotenbergOptions.Timeout` | 2 minutes | How long one conversion may take. |

Gotenberg converts every document that reaches it. Run the container on the private network of the application, or with a user
name and a password. Use https for an address outside the private network, because the document and the password go over that
connection.

## Convert a document

The Tenancy sample of DTS Pro returns the summary of the inspections of a project as a PDF, with
`GET /projects/{id}/inspections/summary.pdf`. The handler writes a Word document of one page and converts the document. The handler
then converts a list of the inspections and adds its pages after the summary page. [Merge PDFs](#merge-pdfs) shows this step.

**Inspections.Application/Summaries/Queries/GetInspectionSummaryPdf.cs**

```csharp
var page = await converter.ConvertToPdfAsync(
    new DocumentToConvert("summary.docx", SummaryDocument.Write(count, summary.From, summary.Until)), cancellationToken);
if (page.IsFailure)
{
    return page;
}
```

The route returns the bytes of the PDF with the content type of the result.

**Inspections.Api/Summaries/Rest/SummariesEndpoints.cs**

```csharp
var pdf = (await sender.Send(new GetInspectionSummaryPdfQuery(id), cancellationToken)).Value;
return Results.Bytes(pdf.Content, pdf.ContentType, "summary.pdf");
```

- The provider reads the format from the extension of the file name. The package sends Gotenberg the name `document.docx`, so the
  name of the file stays out of the log of Gotenberg.
- `ExportBookmarks = true` on `DocumentToConvert` gives the PDF a named destination for each bookmark of the document.
- A Word content control keeps its text in the PDF, because the package switches the export of form fields off.

## Merge PDFs

`MergePdfsAsync` returns one PDF with the pages of every PDF in the list, in the order of the list. In the sample, the first PDF
is the summary and the second PDF is the list of the inspections.

The diagram shows the merge in the sample. Purple marks the merge, green marks the PDFs that the handler has, and grey marks
Gotenberg outside the application.

```mermaid
flowchart LR
    summary["<b>Summary</b><br/><small>PDF, one page</small>"] --> merge["<b>MergePdfsAsync</b><br/><small>order of the list</small>"]
    titles["<b>List of inspections</b><br/><small>PDF</small>"] --> merge
    merge --> gotenberg["<b>Gotenberg</b><br/><small>merges the pages</small>"]
    gotenberg --> result["<b>One PDF</b><br/><small>summary, then list</small>"]
    classDef strong fill:#5b2ec933,stroke:#5b2ec9,stroke-width:2px
    classDef good fill:#1f8a5b26,stroke:#1f8a5b
    classDef muted fill:none,stroke:#9a9ab5,stroke-dasharray:4 3,color:#9a9ab5
    class merge strong
    class summary,titles,result good
    class gotenberg muted
```

**Inspections.Application/Summaries/Queries/GetInspectionSummaryPdf.cs**

```csharp
var titles = await summaries.ListTitlesAsync(query.Project, cancellationToken);
var list = await converter.ConvertToPdfAsync(new DocumentToConvert("inspections.docx", SummaryDocument.WriteTitles(titles)), cancellationToken);
return list.IsFailure ? list : await converter.MergePdfsAsync([page.Value.Content, list.Value.Content], cancellationToken);
```

- `MergePdfsAsync` returns `DocumentConversion.Document.TooLarge` when the sizes of the PDFs in the list add up to more than
  `MaxBytes`.
- A list with one PDF returns that PDF, without a request to Gotenberg. An empty list throws an `ArgumentException`.

## Errors

| Error | Kind | Cause |
|---|---|---|
| `DocumentConversion.Converter.NotConfigured` | Conflict | The host has no provider. |
| `DocumentConversion.Converter.Unavailable` | Unexpected | Gotenberg did not answer in time, refused the credentials or failed. |
| `DocumentConversion.Document.TooLarge` | Invalid | The document is larger than `MaxBytes`, or the PDFs of a merge add up to more than `MaxBytes`. |
| `DocumentConversion.Document.NotConvertible` | Invalid | Gotenberg cannot read the document or one of the PDFs. |

A conversion of a long document takes seconds, so run it in a [job](../jobs/overview.md). A job gets another attempt after
`Converter.Unavailable`, because that error is an `UnexpectedError`. The other three errors fail the job at once.
