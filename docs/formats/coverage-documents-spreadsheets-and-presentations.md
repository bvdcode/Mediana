# Documents, spreadsheets and presentations

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#documents-spreadsheets-and-presentations)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="pdf-1"></a>`pdf-1` | PDF — PDF 1.x / ISO 32000-1 page content | .pdf | R ◐ · V ◐ · W □ | A | Current parser/rendering covers a subset; current image extraction is not PDF writing. [pdf](sources.md#pdf) | [pdf-page](../performance/rendering.md#pdf-page), [pdf-scan](../performance/images.md#pdf-scan) |
| <a id="pdf-2"></a>`pdf-2` | PDF — PDF 2.0 / ISO 32000-2 | .pdf | R □ · V □ · W □ | B | [pdf](sources.md#pdf) | — |
| <a id="pdf-a"></a>`pdf-a` | PDF/A — Archival conformance profiles | .pdf | R □ · V □ · W □ | B | Rendering a PDF/A file is distinct from validating or writing a conforming archival document. [pdf](sources.md#pdf) | — |
| <a id="pdf-x"></a>`pdf-x` | PDF/X — Print exchange profiles | .pdf | R □ · V □ · W □ | B | [pdf](sources.md#pdf) | — |
| <a id="pdf-forms"></a>`pdf-forms` | PDF — AcroForm and annotation appearance | .pdf | R ◐ · V ◐ · W □ | B | Current renderer handles supported annotation appearances, not a complete form system. [pdf](sources.md#pdf) | — |
| <a id="pdf-encrypted"></a>`pdf-encrypted` | PDF — Standard encrypted documents | .pdf | R □ · V □ · W □ | B | Authentication/decryption is separate from signature verification and page rendering. [pdf](sources.md#pdf) | — |
| <a id="pdf-3d"></a>`pdf-3d` | PDF — Embedded U3D / PRC annotations | .pdf | R □ · V □ · W □ | C | Embedded geometry decoding and 3D annotation rendering remain separate tasks. [pdf](sources.md#pdf), [discovery](sources.md#discovery) | — |
| <a id="openxml-opc"></a>`openxml-opc` | Open Packaging Conventions — ZIP parts, content types and relationships | .docx .xlsx .pptx | R ◐ · W □ | A | Bounded package reading and content-type page decoder routing are implemented; document layout is registered separately. [office](sources.md#office) | — |
| <a id="docx-transitional"></a>`docx-transitional` | WordprocessingML — OOXML Transitional documents | .docx | R ◐ · V ◐ · W □ | A | Direct page rendering covers multiple sections, styles, text, tables, inline pictures and headers/footers; full Word layout and shaping remain open. [office](sources.md#office) | [word-page](../performance/rendering.md#word-page) |
| <a id="docx-strict"></a>`docx-strict` | WordprocessingML — OOXML Strict documents | .docx | R ◐ · V □ · W □ | B | Reader accepts Strict namespaces; independent Strict document rendering coverage remains open. [office](sources.md#office) | — |
| <a id="docm"></a>`docm` | WordprocessingML — Macro-enabled package, static document content | .docm .dotm | R □ · V □ · W □ | B | Macro execution is not part of static rendering. [office](sources.md#office) | — |
| <a id="dotx"></a>`dotx` | WordprocessingML — Templates | .dotx | R □ · V □ · W □ | B | [office](sources.md#office) | — |
| <a id="xlsx-transitional"></a>`xlsx-transitional` | SpreadsheetML — OOXML Transitional workbooks | .xlsx | R ◐ · V □ · W □ | A | Current streaming workbook reader exposes cell data and cached formula values; styled page rendering and formula evaluation remain open. [office](sources.md#office) | [spreadsheet-read](../performance/rendering.md#spreadsheet-read) |
| <a id="xlsx-strict"></a>`xlsx-strict` | SpreadsheetML — OOXML Strict workbooks | .xlsx | R ◐ · V □ · W □ | B | Reader recognizes Strict SpreadsheetML namespaces; dedicated Strict corpus coverage and page rendering remain open. [office](sources.md#office) | — |
| <a id="xlsm"></a>`xlsm` | SpreadsheetML — Macro-enabled workbook, static content | .xlsm .xltm | R □ · V □ · W □ | B | Macro execution is separate from workbook rendering. [office](sources.md#office) | — |
| <a id="xlsb"></a>`xlsb` | Excel binary workbook — BIFF12 in OPC package | .xlsb | R □ · V □ · W □ | B | [office](sources.md#office) | — |
| <a id="xltx"></a>`xltx` | SpreadsheetML — Workbook templates | .xltx | R □ · V □ · W □ | B | [office](sources.md#office) | — |
| <a id="pptx-transitional"></a>`pptx-transitional` | PresentationML — OOXML Transitional presentations | .pptx | R ◐ · V ◐ · W □ | A | Current static slide reader/renderer covers supported masters, themes, text, shapes and pictures; complete layout and animation remain open. [office](sources.md#office) | [presentation-slide](../performance/rendering.md#presentation-slide) |
| <a id="pptx-strict"></a>`pptx-strict` | PresentationML — OOXML Strict presentations | .pptx | R ◐ · V ◐ · W □ | B | Current reader/renderer recognizes Strict namespaces; dedicated Strict corpus coverage remains open. [office](sources.md#office) | — |
| <a id="pptm"></a>`pptm` | PresentationML — Macro-enabled presentation, static content | .pptm .potm | R □ · V □ · W □ | B | [office](sources.md#office) | — |
| <a id="potx"></a>`potx` | PresentationML — Templates and slideshow packages | .potx .ppsx | R □ · V □ · W □ | B | [office](sources.md#office) | — |
| <a id="pptx-animation"></a>`pptx-animation` | PresentationML — Slide transitions and animation timing | .pptx | R □ · V □ · W □ | B | Static slide rendering does not close timed presentation rendering. [office](sources.md#office) | — |
| <a id="doc-binary"></a>`doc-binary` | Word binary — Legacy DOC revisions | .doc .dot | R ◐ · V ◐ · W □ | B | Word 97–2003 pages with formatted text, tables, lists, headers, footers, JPEG/PNG pictures and floating drawings. Complex text wrapping remains open. [office](sources.md#office) | — |
| <a id="xls-binary"></a>`xls-binary` | Excel binary — BIFF5 / BIFF8 workbooks | .xls .xlt | R ◐ · V □ · W □ | B | Current reader covers a bounded OLE/BIFF8 workbook subset; earlier BIFF revisions and styled rendering remain open. [office](sources.md#office) | — |
| <a id="ppt-binary"></a>`ppt-binary` | PowerPoint binary — Legacy presentation revisions | .ppt .pps .pot | R □ · V □ · W □ | B | [office](sources.md#office) | — |
| <a id="publisher"></a>`publisher` | Microsoft Publisher — Quill and OfficeArt publications | .pub | R ◐ · V ◐ · W □ | B | Static pages with text frames and supported simple geometry. [office](sources.md#office), [publisher](sources.md#publisher) | — |
| <a id="rtf"></a>`rtf` | Rich Text Format — Formatted text and embedded resources | .rtf | R ◐ · V ◐ · W □ | B | Styled paragraphs and inline PNG/JPEG pictures. [office](sources.md#office), [discovery](sources.md#discovery) | — |
| <a id="odt"></a>`odt` | OpenDocument Text — ODF text documents | .odt .ott .fodt | R ◐ · V ◐ · W □ | B | Packaged text and inline pictures with page dimensions and styles. [odf](sources.md#odf) | — |
| <a id="ods"></a>`ods` | OpenDocument Spreadsheet — ODF workbooks | .ods .ots .fods | R ◐ · V ◐ · W □ | B | Packaged sheets with cached values and basic cell formatting. [odf](sources.md#odf) | — |
| <a id="odp"></a>`odp` | OpenDocument Presentation — ODF presentations | .odp .otp .fodp | R ◐ · V ◐ · W □ | B | Packaged static slides with text, supported vector shapes and images. [odf](sources.md#odf) | — |
| <a id="odg"></a>`odg` | OpenDocument Graphics — ODF drawings | .odg .otg .fodg | R □ · V □ · W □ | B | [odf](sources.md#odf) | — |
| <a id="xps"></a>`xps` | XPS — Microsoft XPS document packages | .xps | R □ · V □ · W □ | B | [xps](sources.md#xps), [discovery](sources.md#discovery) | — |
| <a id="openxps"></a>`openxps` | OpenXPS — ECMA-388 packages | .oxps | R □ · V □ · W □ | B | [xps](sources.md#xps) | — |
| <a id="epub-reflow"></a>`epub-reflow` | EPUB — Reflowable EPUB 2/3 publications | .epub | R □ · V □ · W □ | B | [epub](sources.md#epub) | — |
| <a id="epub-fixed"></a>`epub-fixed` | EPUB — Fixed-layout publications | .epub | R □ · V □ · W □ | B | [epub](sources.md#epub) | — |
| <a id="fb2"></a>`fb2` | FictionBook — FB2 / zipped FB2 | .fb2 .fb2.zip | R □ · V □ · W □ | C | [discovery](sources.md#discovery) | — |
| <a id="html-static"></a>`html-static` | HTML / CSS — Static document and print layout | .html .htm .xhtml | R □ · V □ · W □ | B | Explicitly define supported layout, resource and pagination features before implementation. [html](sources.md#html) | — |
| <a id="markdown"></a>`markdown` | Markdown — Document text and defined dialects | .md .markdown | R □ · V □ · W □ | C | [discovery](sources.md#discovery) | — |
| <a id="plain-text"></a>`plain-text` | Plain text — Unicode text layout | .txt | R □ · V □ · W □ | B | [html](sources.md#html), [opentype](sources.md#opentype) | — |
| <a id="csv"></a>`csv` | Delimited text — CSV / TSV tabular interchange | .csv .tsv | R □ · W □ | B | Styled spreadsheet/page rendering is not implied by parsing delimited values. [discovery](sources.md#discovery) | — |
