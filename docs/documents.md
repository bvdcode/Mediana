# Documents

Document modules expose reading and rendering independently. XLS and XLSX share value contracts; their file parsers are separate. No Office installation or intermediate PDF is used for PowerPoint rasterization.

## Saved OpenDocument thumbnails

`Mediana.Documents.OpenDocument` can extract the original PNG saved inside an ODT, ODS, ODP or ODG package. The reader borrows a readable, seekable stream and opens only the media type and thumbnail entries. An OpenDocument package without a saved thumbnail returns `null`.

```csharp
using Mediana.Documents.OpenDocument;

await using FileStream input = File.OpenRead("diagram.odg");
byte[]? thumbnail = await OpenDocumentThumbnailReader.ReadAsync(input,
    maximumThumbnailBytes: 4 * 1024 * 1024, cancellationToken: token);
```

The CLI extracts the saved PNG with `mediana cover odf diagram.odg preview.png`.

## Presentation previews

```csharp
using Mediana.Documents.Presentation;
using Mediana.Drawing;

byte[] encoded = await File.ReadAllBytesAsync("presentation.pptx", token);
using PresentationDocument presentation = PresentationReader.Open(encoded, cancellationToken: token);
TextOptions text = await TextResources.LoadSystemAsync(new() { SubstituteMissingFonts = true }, token);
using PixelBuffer slide = await PresentationRenderer.RenderAsync(presentation, 0,
    new() { MaximumWidth = 1200, MaximumHeight = 1200, Text = text }, token);
```

Slide indexes are zero based. `Slides` describes the presentation without rendering. `Width` and `Height` use points and validate the declared slide size when accessed. Opening a presentation and extracting slide text or speaker notes do not require `p:sldSz` or valid numeric dimensions. Rendering and image metadata still require valid dimensions; no default slide size is substituted. `PresentationPageDecoder` registers page decoding with `OpenXmlImageDecoder`; the CLI supports `mediana -i presentation.pptx preview.png --page 1`.

`PresentationReader.Open` also accepts a readable seekable `Stream`. The shared `OpenXmlPackage.Open` uses the same stream contract. ZIP directory metadata is indexed once; only requested XML and image parts are read. The compressed package is not copied into a managed array:

```csharp
using FileStream input = File.OpenRead("presentation.pptx");
using PresentationDocument presentation = PresentationReader.Open(input, cancellationToken: token);
```

Streams are borrowed by default. Keep them unchanged and open until the document is disposed; `leaveOpen: false` transfers disposal responsibility, including failed initialization. Nonseekable inputs are rejected. Package byte, part and XML limits remain active; configure `PresentationReaderOptions.Package` for larger inputs. `MaximumInputBytes` is a 64-bit bound for stream inputs.

The renderer reads the selected slide, its layout, master and theme. It uses Drawing for shapes, text and inline artwork, and the shared image registry for embedded pictures. Registering a decoder through `Images` also makes it available to the presentation. Pictures receive the same allocation budget and sRGB preparation as other documents. `TextResources` and `TextOptions` are shared with Word, SVG and PDF.

Picture fills (`blipFill`) use the same decoding and image cache for shapes, backgrounds, table cells and picture objects. Relationships resolve in the part declaring the fill, including inherited layouts, masters and theme styles. Source cropping, destination insets, geometry clipping, stretched fills, tiled fills, tile alignment/offsets/mirroring and fixed opacity reduction are supported. Tiling samples the retained frame directly without creating an expanded texture buffer.

A missing tile/stretch choice uses tiled placement. Tile size uses the fill's nonzero `dpi`; otherwise `PresentationRenderOptions.ImageDpi` supplies the source pixel resolution (96 by default). Embedded physical-density metadata is not imported automatically. A fill with `rotWithShape="false"` inside a rotated shape remains unsupported.

Supported drawing elements include groups, offsets, rotation, reflection, inherited placeholders, solid and linear gradient fills, solid outlines, common preset shapes, numeric custom paths, cropped/stretched pictures and horizontal paragraph text. Normal text autofit measures prepared glyphs before drawing; horizontal and vertical overflow follow the stored body properties. Chart/SmartArt frames, theme-styled tables, vertical text and unsupported geometry report their feature explicitly. Animation playback and automatic bullet numbering remain open.

## Sequential spreadsheets

Reference `Mediana.Documents.Excel` to open either XLS or XLSX from the same stream API.

```csharp
using Mediana.Documents.Excel;
using Mediana.Documents.Spreadsheets;

using Stream input = File.OpenRead(path);
using SpreadsheetWorkbook workbook = ExcelReader.Open(input, cancellationToken: token);
SpreadsheetSheet sheet = workbook.Sheets.First(s => s.Kind == SpreadsheetSheetKind.Worksheet);
foreach (SpreadsheetRow row in workbook.ReadRows(sheet.Index, token))
{
    foreach (SpreadsheetCell cell in row.Cells)
    {
        Console.WriteLine(cell.Value);
    }
}
```

The reader identifies the container from its prefix. The XLS reader validates the CFB/BIFF8 workbook stream and the XLSX reader validates the OPC workbook main part. Rows are read on demand. `xlsOptions` and `xlsxOptions` configure the corresponding reader.

The binary reader supports BIFF8. Other BIFF versions and encrypted workbooks report unsupported input.

A seekable stream contains the whole file and is opened from byte zero. XLSX reads selected ZIP parts directly from it. Binary XLS and forward-only streams use bounded in-memory input. A forward-only stream starts at its current position. The caller owns the stream and should keep it open until the workbook is disposed.

Rows and cells retain their zero-based source coordinates. Missing rows/cells are not synthesized. Values distinguish blank, text, number, Boolean, error and date/time. Number formats determine numeric date values; the original serial and the workbook's 1900/1904 date system remain available. The fictitious 1900-02-29 has no `DateTime` value.

`SpreadsheetCell.Formula` preserves a formula's source and whether a cached result exists. XLS retains binary tokens and auxiliary data; XLSX retains expression text, shared/array metadata and reference ranges. Formula evaluation and expansion of shared formulas are not performed. A missing cache remains blank with `HasCachedValue == false`; a cached empty string remains text.

## Unicode text blocks

`IDocumentTextSource.ReadText` provides the same lazy contract for PDF, DOCX, PPTX, XLS and XLSX:

```csharp
using Mediana.Documents;
using Mediana.Documents.Word;

IDocumentTextSource document = new WordTextReader(encoded);
foreach (DocumentTextBlock block in document.ReadText(
    new() { StartPartIndex = 0, PartCount = 1 }, token))
{
    string text = block.Text;
    IReadOnlyList<DocumentTextPathSegment> path = block.Path;
    if (EnoughText(text)) { break; }
}
```

`Path` describes structural ancestors and the current block, including table rows and cells. `PartIndex` identifies the PDF page, DOCX section, presentation slide or worksheet. `PartName` identifies an XML part or sheet when available. A logical PDF paragraph may emit multiple fragments with the same path. Paragraph text preserves stored Unicode, tabs and line breaks; generated field results, list numbers or formula values are not recomputed.

DOCX text follows body order, excluding deleted/moved-away content and field instructions. PPTX follows stored slide shape order. Neither requires fonts, pagination or embedded-image decoding. Spreadsheet text follows sheet, row and cell order.

Office text extraction can include auxiliary text explicitly:

```csharp
DocumentTextOptions options = new()
{
    IncludeHeaders = true,
    IncludeFooters = true,
    IncludeSpeakerNotes = true
};
foreach (DocumentTextBlock block in document.ReadText(options, token))
{
    DocumentTextSourceKind source = block.SourceKind;
    string? packagePart = block.PartName;
    DocumentHeaderFooterVariant? variant = block.HeaderFooterVariant;
}
```

All three switches default to `false`. DOCX emits each selected section's body,
then headers, then footers. Each margin uses default, first and even variant
order; variants omitted by a section inherit their preceding section's part.
Every stored or inherited variant is included, even when page-layout settings
would hide it. A reused part is emitted for each selected section and variant;
text extraction does not paginate or repeat it for physical pages. `PartIndex`
remains the section index and `PartName` identifies the actual source XML part.
`HeaderFooterVariant` records the variant. Paths include a `Header` or `Footer`
ancestor whose index is 0 for default, 1 for first and 2 for even, followed by
paragraph, table/cell or text-box structure. `WordDocument.ReadText` supports
the same switches for already parsed documents; `WordTextReader` reads text
directly without requiring page geometry, fonts or image content.

`WordTextReader.Read(Stream, ...)` accepts a readable, seekable stream containing
the whole DOCX package. It opens the package when enumeration starts and reads
the selected text parts on demand. The caller retains ownership of the stream,
including after early completion or cancellation.

PPTX emits notes after the selected slide's text. `SourceKind` is
`SpeakerNotes`, `PartName` points to the notes part, and the path retains the
slide, a `SpeakerNotes` ancestor and shape/table/paragraph positions. Stored
body and custom shape text is included; date, header, footer, slide-number and
slide-image placeholders are excluded from speaker notes. Notes masters,
themes, font programs and image parts are not opened for text extraction.

The same block/character limits cover body and auxiliary text. Disabled parts
are not opened. Cancellation is checked while reading and between blocks;
`Take`, `First` or disposing an enumerator stops before subsequent paragraphs,
auxiliary parts and selected document parts are processed. Both Strict and
Transitional Open XML packages preserve Unicode, stored field results, tabs,
line breaks and declared structure. Tests cover inherited and overridden
variants, selected sections, notes placeholders, malformed optional parts,
source metadata, output budgets and early completion.


`PdfDocument.ReadText` uses ToUnicode maps, simple font encodings and ActualText without opening font programs or rasterizing images. Logical tags supply `DocumentTextStructure.Declared`. Untagged lines use geometric ordering and are marked `Reconstructed`; this does not claim semantic reconstruction of columns, headings or tables. PDF inline-image content streams and composite encodings other than Identity-H remain open.

Enumerators release their active part readers when disposed, including on `break`, `Take` or cancellation. A workbook/presentation borrows its input until disposed. A PDF opened with `PdfReader.Open` also borrows its memory; `ReadAsync` owns the bytes read from the caller's stream. Do not mutate borrowed data or dispose its document while enumerating.

Limits reject excessive output instead of truncating it. Use `StartPartIndex`/`PartCount` for part selection, and normal enumeration control for early completion. `DocumentTextOptions.WarningHandler` receives decoding recovery diagnostics. Parsing limits are configurable in the format-specific reader options.

## Validation

Document tests cover independent CFB and OPC parsers, sparse coordinates, typed values, cached formulas, shared-string continuation, Unicode mappings, declared/reconstructed reading order, cancellation and early disposal. Presentation checks compare reference pixels, inherited placeholders, automatic text sizing, per-axis overflow, shared image decoding and single-buffer publication. Picture-fill checks cover inherited resource ownership, cropping, clipping, rotation, tiling, opacity, malformed geometry, allocation limits and cancellation cleanup. The public-reader and positive picture-fill checks also run in the Native AOT executable.

Text extraction passed on 18 DOCX and 14 PPTX documents and two independent BIFF8 workbooks. First-slide previews succeeded for all 14 presentations with picture fills, common ICC matrix/TRC conversion and the CLI's explicit JFIF chroma-conflict policy. All six distinct embedded RGB profiles matched LittleCMS conversion within one 8-bit RGB level; alpha matched exactly. The large-file checks cover seekable package access and bounded working storage.

A 1.53 GiB PPTX completed first-slide rendering from a file stream under a 1.5 GiB managed heap limit. At 200 px the process peaked at 65.7 MiB and completed reading, rendering and PNG writing in 265 ms; at 2560 px it peaked at 181.2 MiB and completed in 579 ms. These are individual Release runs on .NET 11 with two logical processors and Server GC. The selected slide, configured package/raster limits and image content determine working memory; the package size alone does not establish a render-memory bound.

## Specifications

- [Microsoft PresentationML structure](https://learn.microsoft.com/en-us/office/open-xml/presentation/structure-of-a-presentationml-document)
- [DrawingML picture fills](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.blipfill)
- [DrawingML tile placement](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.tile)
- [Microsoft SpreadsheetML sheets](https://learn.microsoft.com/en-us/office/open-xml/spreadsheet/working-with-sheets)
- [MS-CFB](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-cfb/53989ce4-7b05-4f8d-829b-d08d6148375b)
- [MS-XLS](https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-xls/cd03cb5f-ca02-4934-a391-bb674cb8aa06)
- [PDF 1.7 reference, sections 5.9 and 10.6–10.8](https://opensource.adobe.com/dc-acrobat-sdk-docs/pdfstandards/pdfreference1.7old.pdf)

- [Microsoft Word header references and inheritance](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.headerreference)
- [Microsoft presentation placeholder types](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.presentation.placeholdervalues)
