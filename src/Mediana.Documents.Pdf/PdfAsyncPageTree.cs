// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Pdf
{
    internal class PdfAsyncPageTree(PdfStorage storage, PdfValue root, int count)
    {
        private readonly Dictionary<int, PdfPageSource> _pages = [];
        internal int Count { get; } = count;

        internal async ValueTask<PdfPageSource> GetAsync(int pageNumber, CancellationToken token)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(pageNumber, Count);
            token.ThrowIfCancellationRequested();
            if (_pages.TryGetValue(pageNumber, out PdfPageSource? page)) { return page; }

            int remaining = pageNumber;
            int depth = 0;
            PdfValue reference = root;
            PdfValue media = PdfValue.Null, crop = PdfValue.Null, resources = PdfValue.Null;
            int rotation = 0;
            HashSet<PdfValue> visited = [];
            while (true)
            {
                PdfValue node = await storage.ResolveAsync(reference, token).ConfigureAwait(false);
                if (depth++ >= storage.Budget.Options.MaximumDepth || !visited.Add(node))
                { throw new InvalidDataException("Cyclic or excessive PDF page tree."); }
                if (node.Get("MediaBox").Kind != PdfValueKind.Null) { media = await ReadAsync(node, "MediaBox").ConfigureAwait(false); }
                if (node.Get("CropBox").Kind != PdfValueKind.Null) { crop = await ReadAsync(node, "CropBox").ConfigureAwait(false); }
                if (node.Get("Resources").Kind != PdfValueKind.Null) { resources = node.Get("Resources"); }
                if (node.Get("Rotate").Kind != PdfValueKind.Null) { rotation = (await ReadAsync(node, "Rotate").ConfigureAwait(false)).Integer(); }
                if ((await ReadAsync(node, "Type").ConfigureAwait(false)).Name() == "Page")
                {
                    if (remaining != 1) { throw new InvalidDataException("PDF page count disagrees with its page tree."); }
                    PdfValue unit = await ReadAsync(node, "UserUnit").ConfigureAwait(false);
                    page = PdfDocument.CreatePage(node, resources, media, crop, rotation,
                        unit.Kind == PdfValueKind.Null ? 1 : unit.Numeric(), pageNumber) with
                    {
                        Reference = reference
                    };
                    _pages.Add(pageNumber, page);
                    return page;
                }
                PdfValue kids = await ReadAsync(node, "Kids").ConfigureAwait(false);
                if (kids.Kind != PdfValueKind.Array) { throw new InvalidDataException("Missing PDF page children."); }
                reference = PdfValue.Null;
                foreach (PdfValue item in kids.Items)
                {
                    PdfValue child = await storage.ResolveAsync(item, token).ConfigureAwait(false);
                    int children = (await ReadAsync(child, "Type").ConfigureAwait(false)).Name() switch
                    {
                        "Page" => 1,
                        "Pages" => CheckedCount(await ReadAsync(child, "Count").ConfigureAwait(false), storage.Budget.Options),
                        _ => throw new InvalidDataException("Unexpected PDF page tree node.")
                    };
                    if (remaining <= children) { reference = item; break; }
                    remaining -= children;
                }
                if (reference.Kind == PdfValueKind.Null) { throw new InvalidDataException("PDF page count disagrees with its page tree."); }
            }

            ValueTask<PdfValue> ReadAsync(PdfValue node, string key) => storage.ResolveAsync(node.Get(key), token);
        }

        internal static int CheckedCount(PdfValue value, PdfReaderOptions options)
        {
            int count = value.Integer();
            if (count < 0 || count > options.MaximumPages) { throw new InvalidDataException("PDF page count exceeds its limit."); }
            return count;
        }
    }
}
