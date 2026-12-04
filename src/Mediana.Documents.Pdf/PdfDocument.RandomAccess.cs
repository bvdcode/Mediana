// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Documents.Pdf
{
    public partial class PdfDocument
    {
        private PdfAsyncPageTree? _pageTree;
        private readonly SemaphoreSlim? _rangeOperations;
        private PdfValue _catalog = PdfValue.Null;
        private bool _structureReady;

        private PdfDocument(PdfStorage storage, PdfValue catalog, PdfOptionalContent optionalContent, PdfAsyncPageTree tree)
        {
            _storage = storage;
            _catalog = catalog;
            _pageTree = tree;
            _optionalContent = optionalContent;
            _rangeOperations = new(1);
            Warnings = [];
        }

        internal static async ValueTask<PdfDocument> OpenAsync(PdfStorage storage, CancellationToken token)
        {
            PdfValue catalog = await storage.ResolveAsync(storage.Trailer.Get("Root"), token).ConfigureAwait(false);
            if ((await storage.ResolveAsync(catalog.Get("Type"), token).ConfigureAwait(false)).Name() != "Catalog")
            { throw new InvalidDataException("Missing PDF catalog."); }
            PdfValue reference = catalog.Get("Pages");
            PdfValue root = await storage.ResolveAsync(reference, token).ConfigureAwait(false);
            if ((await storage.ResolveAsync(root.Get("Type"), token).ConfigureAwait(false)).Name() != "Pages")
            { throw new InvalidDataException("Missing PDF page tree."); }
            int count = PdfAsyncPageTree.CheckedCount(await storage.ResolveAsync(root.Get("Count"), token).ConfigureAwait(false), storage.Budget.Options);
            PdfDependencies metadata = new(storage, textOnly: false, token);
            await metadata.PrepareMetadataAsync(catalog.Get("OCProperties")).ConfigureAwait(false);
            return new(storage, catalog, new(storage, catalog, token), new(storage, reference, count));
        }

        private void RequireMemory()
        {
            if (_rangeOperations is not null) { throw new InvalidOperationException("Use the asynchronous APIs for a PDF opened from a range source."); }
        }

        /// <summary>Reads the selected page's inherited dimensions and orientation without decoding its contents.</summary>
        public async ValueTask<PdfPageInfo> LoadPageInfoAsync(int pageNumber, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_rangeOperations is null) { return GetPageInfo(pageNumber); }
            await _rangeOperations.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                _ = RequireOpen();
                return (await _pageTree!.GetAsync(pageNumber, cancellationToken).ConfigureAwait(false)).Info;
            }
            finally { _rangeOperations.Release(); }
        }

        /// <summary>Reads and interprets one page. The returned page owns its images independently of the source.</summary>
        public ValueTask<PdfPage> LoadPageAsync(int pageNumber, CancellationToken cancellationToken = default) =>
            InterpretAsync(pageNumber, null, cancellationToken);

        internal async ValueTask<PdfPage> InterpretAsync(int pageNumber, double? samplesPerPoint, CancellationToken token)
        {
            if (_rangeOperations is null) { return Interpret(pageNumber, samplesPerPoint, token); }
            await _rangeOperations.WaitAsync(token).ConfigureAwait(false);
            try
            {
                PdfStorage storage = RequireOpen();
                PdfPageSource page = await RangePageAsync(pageNumber, token).ConfigureAwait(false);
                PdfDependencies dependencies = new(storage, textOnly: false, token, OptionalContent);
                page = page with { Contents = await dependencies.PreparePageAsync(page).ConfigureAwait(false) };
                return new PdfInterpreter(storage, OptionalContent, token, samplesPerPoint).Interpret(page);
            }
            finally { _rangeOperations.Release(); }
        }

        private async ValueTask<PdfPageSource> RangePageAsync(int number, CancellationToken token)
        {
            PdfStorage storage = RequireOpen();
            PdfPageSource page = await _pageTree!.GetAsync(number, token).ConfigureAwait(false);
            return page with { Resources = await storage.ResolveAsync(page.Resources, token).ConfigureAwait(false) };
        }

        /// <summary>Reads text page by page. Stopping enumeration prevents reads for subsequent pages.
        /// Tagged blocks retain their declared paths within each selected page.</summary>
        public async IAsyncEnumerable<DocumentTextBlock> ReadTextAsync(DocumentTextOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            options ??= new();
            options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            if (_rangeOperations is null)
            {
                foreach (DocumentTextBlock block in ReadText(options, cancellationToken)) { yield return block; }
                yield break;
            }
            _ = RequireOpen();
            DocumentTextBudget budget = new(options);
            for (int index = options.StartPartIndex; index < PageCount && options.IncludesPart(index); index++)
            {
                await _rangeOperations.WaitAsync(cancellationToken).ConfigureAwait(false);
                IEnumerator<DocumentTextBlock> iterator;
                try
                {
                    PdfStorage storage = RequireOpen();
                    PdfDependencies dependencies = new(storage, textOnly: true, cancellationToken, OptionalContent);
                    if (!_structureReady)
                    {
                        await dependencies.PrepareMetadataAsync(_catalog.Get("StructTreeRoot")).ConfigureAwait(false);
                        _structureReady = true;
                    }
                    PdfPageSource page = await RangePageAsync(index + 1, cancellationToken).ConfigureAwait(false);
                    page = page with { Contents = await dependencies.PreparePageAsync(page).ConfigureAwait(false) };
                    PdfDocumentText source = new(storage, [page], OptionalContent, options, cancellationToken, pageOffset: index, singlePage: true);
                    iterator = source.Read().GetEnumerator();
                }
                finally { _rangeOperations.Release(); }
                using (iterator)
                {
                    while (true)
                    {
                        DocumentTextBlock block;
                        await _rangeOperations.WaitAsync(cancellationToken).ConfigureAwait(false);
                        try
                        {
                            _ = RequireOpen();
                            if (!iterator.MoveNext()) { break; }
                            block = iterator.Current;
                            budget.Consume(block.Text, cancellationToken);
                        }
                        finally { _rangeOperations.Release(); }
                        yield return block;
                    }
                }
            }
        }
    }
}
