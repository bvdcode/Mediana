// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Pdf
{
    internal class PdfDependencies(PdfStorage storage, bool textOnly, CancellationToken token, PdfOptionalContent? optionalContent = null)
    {
        private readonly HashSet<(PdfObject Object, PdfValue Resources, bool Streams)> _visited = [];
        private readonly HashSet<(PdfObject Object, PdfValue Resources)> _glyphs = [];
        private readonly PdfBudget _syntaxBudget = new(storage.Budget.Options);
        private PdfValue _pageResources = PdfValue.Null;
        private int _operations;

        internal async ValueTask<ReadOnlyMemory<byte>> PreparePageAsync(PdfPageSource page)
        {
            _pageResources = page.Resources;
            PdfValue source = page.Dictionary.Get("Contents");
            PdfValue contents = await storage.ResolveAsync(source, token).ConfigureAwait(false);
            if (contents.Kind == PdfValueKind.Array)
            {
                foreach (PdfValue stream in contents.Items) { await PrepareStreamAsync(stream).ConfigureAwait(false); }
            }
            else if (contents.Kind != PdfValueKind.Null) { await PrepareStreamAsync(source).ConfigureAwait(false); }

            ReadOnlyMemory<byte> bytes = PdfPageContents.Read(storage, source, token);
            await PrepareContentAsync(bytes, page.Resources, 0).ConfigureAwait(false);
            if (textOnly) { return bytes; }
            await PrepareGroupAsync(page.Dictionary.Get("Group"), page.Resources, 0).ConfigureAwait(false);
            await VisitAsync(page.Dictionary.Get("Group"), page.Resources, 0, true).ConfigureAwait(false);
            await PrepareAnnotationsAsync(page.Dictionary.Get("Annots"), page.Resources).ConfigureAwait(false);
            return bytes;
        }

        private async ValueTask PrepareAnnotationsAsync(PdfValue reference, PdfValue resources)
        {
            PdfValue annotations = await storage.ResolveAsync(reference, token).ConfigureAwait(false);
            if (annotations.Kind != PdfValueKind.Array) { return; }
            foreach (PdfValue item in annotations.Items)
            {
                PdfValue annotation = await storage.ResolveAsync(item, token).ConfigureAwait(false);
                if (!await IsVisibleAsync(annotation.Get("OC"), resources, 0).ConfigureAwait(false)) { continue; }
                PdfValue flags = await storage.ResolveAsync(annotation.Get("F"), token).ConfigureAwait(false);
                if (flags.Kind == PdfValueKind.Number && (flags.Integer() & (2 | 32)) != 0) { continue; }
                await VisitAsync(item, resources, 0, true).ConfigureAwait(false);
                PdfValue appearances = await storage.ResolveAsync(annotation.Get("AP"), token).ConfigureAwait(false);
                PdfValue subtype = await storage.ResolveAsync(annotation.Get("Subtype"), token).ConfigureAwait(false);
                if (appearances.Kind != PdfValueKind.Null || subtype.Text != "Widget") { continue; }
                HashSet<PdfValue> visited = [];
                PdfValue field = await storage.ResolveAsync(annotation.Get("Parent"), token).ConfigureAwait(false);
                while (field.Kind != PdfValueKind.Null)
                {
                    CheckDepth(visited.Count);
                    if (field.Kind != PdfValueKind.Dictionary || !visited.Add(field))
                    { throw new InvalidDataException("Invalid PDF widget field inheritance."); }
                    await storage.ResolveAsync(field.Get("FT"), token).ConfigureAwait(false);
                    await storage.ResolveAsync(field.Get("V"), token).ConfigureAwait(false);
                    await storage.ResolveAsync(field.Get("RV"), token).ConfigureAwait(false);
                    field = await storage.ResolveAsync(field.Get("Parent"), token).ConfigureAwait(false);
                }
            }
        }

        internal ValueTask PrepareMetadataAsync(PdfValue value) => VisitAsync(value, PdfValue.Null, 0, false);

        private async ValueTask PrepareStreamAsync(PdfValue reference)
        {
            PdfObject obj = await storage.LoadObjectAsync(reference, token).ConfigureAwait(false);
            await storage.ReadDecodedAsync(obj, token).ConfigureAwait(false);
        }

        private async ValueTask PrepareContentAsync(ReadOnlyMemory<byte> bytes, PdfValue resources, int depth)
        {
            CheckDepth(depth);
            PdfSyntax syntax = new(bytes, _syntaxBudget, token);
            List<PdfValue> args = [];
            Stack<bool> visibility = [];
            bool visible = true;
            while (true)
            {
                syntax.Skip();
                if (syntax.Position == bytes.Length) { return; }
                PdfValue value = syntax.Read();
                if (value.Kind != PdfValueKind.Keyword) { args.Add(value); continue; }
                if (++_operations > storage.Budget.Options.MaximumOperations) { throw new InvalidDataException("PDF content exceeds its operation limit."); }
                switch (value.Text)
                {
                    case "Tf": await NamedAsync("Font", 0).ConfigureAwait(false); break;
                    case "Do" when visible || textOnly:
                        PdfValue target = await FindAsync("XObject", 0).ConfigureAwait(false);
                        if (target.Kind == PdfValueKind.Reference)
                        {
                            PdfValue definition = (await storage.LoadObjectAsync(target, token).ConfigureAwait(false)).Value;
                            PdfValue subtype = await storage.ResolveAsync(definition.Get("Subtype"), token).ConfigureAwait(false);
                            if (visible && (!textOnly || subtype.Text == "Form") &&
                                await IsVisibleAsync(definition.Get("OC"), resources, depth + 1).ConfigureAwait(false))
                            { await VisitAsync(target, resources, depth + 1, true).ConfigureAwait(false); }
                        }
                        break;
                    case "gs": await NamedAsync("ExtGState", 0).ConfigureAwait(false); break;
                    case "BMC":
                        visibility.Push(visible);
                        break;
                    case "BDC":
                        visibility.Push(visible);
                        if (args.Count < 2) { break; }
                        PdfValue properties = args[1].Kind == PdfValueKind.Name ? await FindAsync("Properties", 1).ConfigureAwait(false) : args[1];
                        if (args[0].Text == "OC") { visible &= await IsVisibleAsync(properties, resources, depth + 1).ConfigureAwait(false); }
                        else { await VisitAsync(properties, resources, depth + 1, false).ConfigureAwait(false); }
                        break;
                    case "EMC":
                        if (visibility.TryPop(out bool previous)) { visible = previous; }
                        break;
                    case "sh" when !textOnly: await NamedAsync("Shading", 0).ConfigureAwait(false); break;
                    case "CS" or "cs" when !textOnly: await NamedAsync("ColorSpace", 0).ConfigureAwait(false); break;
                    case "SCN" or "scn" when !textOnly: await NamedAsync("Pattern", args.Count - 1).ConfigureAwait(false); break;
                    case "BI":
                        await VisitAsync(resources.Get("ColorSpace"), resources, depth + 1, !textOnly).ConfigureAwait(false);
                        _ = PdfInlineImage.Read(syntax, storage, resources, false, token, accountDecoded: false);
                        break;
                }
                args.Clear();
            }

            async ValueTask NamedAsync(string category, int index)
            {
                PdfValue value = await FindAsync(category, index).ConfigureAwait(false);
                await VisitAsync(value, resources, depth + 1, true).ConfigureAwait(false);
            }

            async ValueTask<PdfValue> FindAsync(string category, int index)
            {
                if ((uint)index >= args.Count || args[index].Kind != PdfValueKind.Name) { return PdfValue.Null; }
                PdfValue definitions = await storage.ResolveAsync(resources.Get(category), token).ConfigureAwait(false);
                return definitions.Get(args[index].Text);
            }
        }

        private async ValueTask VisitAsync(PdfValue value, PdfValue resources, int depth, bool streams)
        {
            if (value.Kind is not (PdfValueKind.Reference or PdfValueKind.Array or PdfValueKind.Dictionary)) { return; }
            CheckDepth(depth);
            if (value.Kind == PdfValueKind.Reference)
            {
                PdfObject obj = await storage.LoadObjectAsync(value, token).ConfigureAwait(false);
                if (!_visited.Add((obj, resources, streams))) { return; }
                if (obj.HasStream && streams)
                {
                    PdfValue subtype = await storage.ResolveAsync(obj.Value.Get("Subtype"), token).ConfigureAwait(false);
                    if (subtype.Text == "Image")
                    {
                        if (textOnly) { return; }
                        int width = (await storage.ResolveAsync(obj.Value.Get("Width"), token).ConfigureAwait(false)).Integer();
                        int height = (await storage.ResolveAsync(obj.Value.Get("Height"), token).ConfigureAwait(false)).Integer();
                        PdfImageSamples.ValidateDimensions(width, height, storage.Budget.Options.MaximumImagePixels);
                    }
                    if (subtype.Text == "Form" || obj.Value.Get("PatternType").Number == 1)
                    {
                        PdfValue nested = await storage.ResolveAsync(obj.Value.Get("Resources"), token).ConfigureAwait(false);
                        if (nested.Kind == PdfValueKind.Null) { nested = resources; }
                        ReadOnlyMemory<byte> content = await storage.ReadDecodedAsync(obj, token).ConfigureAwait(false);
                        await PrepareContentAsync(content, nested, depth + 1).ConfigureAwait(false);
                        if (!textOnly) { await PrepareGroupAsync(obj.Value.Get("Group"), nested, depth).ConfigureAwait(false); }
                        await VisitEntriesAsync(obj.Value, nested, depth, streams, contentStream: true).ConfigureAwait(false);
                        return;
                    }
                    await VisitAsync(obj.Value, resources, depth + 1, streams).ConfigureAwait(false);
                    await storage.ReadDecodedAsync(obj, token, image: subtype.Text == "Image").ConfigureAwait(false);
                    return;
                }
                await VisitAsync(obj.Value, resources, depth + 1, streams).ConfigureAwait(false);
                return;
            }
            if (value.Kind == PdfValueKind.Array)
            {
                foreach (PdfValue item in value.Items) { await VisitAsync(item, resources, depth + 1, streams).ConfigureAwait(false); }
                return;
            }
            await VisitEntriesAsync(value, resources, depth, streams, contentStream: false).ConfigureAwait(false);
        }

        private async ValueTask VisitEntriesAsync(PdfValue dictionary, PdfValue resources, int depth, bool streams, bool contentStream)
        {
            PdfValue type = await storage.ResolveAsync(dictionary.Get("Type"), token).ConfigureAwait(false);
            if (type.Text is "Page" or "Pages" or "Catalog") { return; }
            if (streams && !textOnly && dictionary.Get("ShadingType").Kind != PdfValueKind.Null)
            { await PrepareColorSpaceAsync(dictionary.Get("ColorSpace"), resources, depth).ConfigureAwait(false); }
            foreach ((string key, PdfValue child) in dictionary.Entries)
            {
                if (key is "Parent" or "Pg" or "Thumb" or "Dest" or "AA" or "ParentTree" or "IDTree" or "Metadata" or "AF" or "Alternates"
                    || key == "P" && type.Text is "StructElem" or "StructTreeRoot"
                    || key == "Resources" && (contentStream || dictionary.Get("CharProcs").Kind != PdfValueKind.Null)
                    || textOnly && key is "FontFile" or "FontFile2" or "FontFile3" or "CharProcs" or "CIDToGIDMap" or "SMask" or "Mask") { continue; }
                if (streams && key == "CharProcs")
                {
                    await PrepareGlyphsAsync(child, dictionary.Get("Resources"), depth + 1).ConfigureAwait(false);
                    continue;
                }
                await VisitAsync(child, resources, depth + 1, streams).ConfigureAwait(false);
            }
        }

        private async ValueTask PrepareGlyphsAsync(PdfValue reference, PdfValue resources, int depth)
        {
            PdfValue dictionary = await storage.ResolveAsync(reference, token).ConfigureAwait(false);
            PdfValue glyphResources = await storage.ResolveAsync(resources, token).ConfigureAwait(false);
            if (glyphResources.Kind == PdfValueKind.Null) { glyphResources = _pageResources; }
            foreach (PdfValue item in dictionary.Entries.Values)
            {
                PdfObject glyph = await storage.LoadObjectAsync(item, token).ConfigureAwait(false);
                if (!_glyphs.Add((glyph, glyphResources))) { continue; }
                ReadOnlyMemory<byte> program = await storage.ReadDecodedAsync(glyph, token).ConfigureAwait(false);
                await PrepareContentAsync(program, glyphResources, depth + 1).ConfigureAwait(false);
            }
        }

        private async ValueTask<bool> IsVisibleAsync(PdfValue reference, PdfValue resources, int depth)
        {
            await VisitAsync(reference, resources, depth + 1, false).ConfigureAwait(false);
            PdfValue membership = await storage.ResolveAsync(reference, token).ConfigureAwait(false);
            return membership.Kind == PdfValueKind.Null || optionalContent is null || optionalContent.IsVisible(membership, token, ref _operations);
        }

        private async ValueTask PrepareGroupAsync(PdfValue value, PdfValue resources, int depth)
        {
            PdfValue group = await storage.ResolveAsync(value, token).ConfigureAwait(false);
            await PrepareColorSpaceAsync(group.Get("CS"), resources, depth).ConfigureAwait(false);
        }

        private async ValueTask PrepareColorSpaceAsync(PdfValue declaration, PdfValue resources, int depth)
        {
            PdfValue space = await storage.ResolveAsync(declaration, token).ConfigureAwait(false);
            if (space.Kind != PdfValueKind.Name || space.Text is "DeviceGray" or "DeviceRGB" or "DeviceCMYK") { return; }
            PdfValue colors = await storage.ResolveAsync(resources.Get("ColorSpace"), token).ConfigureAwait(false);
            await VisitAsync(colors.Get(space.Text), resources, depth + 1, true).ConfigureAwait(false);
        }

        private void CheckDepth(int depth)
        {
            token.ThrowIfCancellationRequested();
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            if (depth >= storage.Budget.Options.MaximumDepth) { throw new InvalidDataException("PDF resource nesting exceeds its limit."); }
        }
    }
}
