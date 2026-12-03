// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Documents.Compound;
using Mediana.Documents.Word;

namespace Mediana.Documents.CompoundOffice
{
    /// <summary>Selects a page renderer for Word and Publisher documents stored in CFB.</summary>
    public class CompoundOfficeImageDecoder(WordReaderOptions? readerOptions = null, WordLayoutOptions? layoutOptions = null,
        WordRenderOptions? renderOptions = null) : IImageDecoder, IImageInfoReader
    {
        public string ImplementationId => "office-cfb.managed.image";
        public int ProbeLength => 8;
        public ImageDecoderFeatures Features => ImageDecoderFeatures.Pages;
        public bool CanDecode(ReadOnlySpan<byte> prefix, long? encodedLength = null) => CompoundFile.HasSignature(prefix);

        public ValueTask<ImageInfo> ReadInfoAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken = default)
        {
            WordReaderOptions options = readerOptions ?? new();
            using CompoundFile file = WordCompoundInput.Open(encoded, options, cancellationToken);
            (string format, WordPageSize size) = IsPublisher(file, cancellationToken)
                ? ("pub", ReadPublisher(file, options, cancellationToken).Size)
                : ("doc", ReadWord(file, options, cancellationToken).PageSize);
            return ValueTask.FromResult(new ImageInfo(format, size.Width, size.Height, ImageDimensionUnit.Points));
        }

        public async ValueTask<VideoFrame> DecodeAsync(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(allocator);
            request.Validate(Features);
            WordReaderOptions options = readerOptions ?? new();
            using CompoundFile file = WordCompoundInput.Open(encoded, options, cancellationToken);
            if (!IsPublisher(file, cancellationToken))
            {
                WordDocument word = ReadWord(file, options, cancellationToken);
                return await WordPageImage.RenderAsync(word, request, allocator, layoutOptions, renderOptions, cancellationToken).ConfigureAwait(false);
            }
            PublisherContents publisher = ReadPublisher(file, options, cancellationToken);
            byte[] geometry = file.ReadStream(["Escher", "EscherStm"], options.Package.MaximumPartBytes, cancellationToken);
            QuillText text = new(file.ReadStream(["Quill", "QuillSub", "Contents"], options.Package.MaximumPartBytes, cancellationToken), publisher, options, cancellationToken);
            WordLayoutOptions settings = await WordPageImage.SettingsAsync(request, layoutOptions, cancellationToken).ConfigureAwait(false);
            WordLayout layout = new PublisherOfficeArt(geometry, publisher, text, options, cancellationToken).Layout(request.PageIndex, settings);
            return await WordPageImage.RenderAsync(layout, 1, request, allocator, renderOptions, cancellationToken).ConfigureAwait(false);
        }

        private static bool IsPublisher(CompoundFile file, CancellationToken token) => file.HasStream("Contents", token)
            && (file.HasStorage("Escher", token) || file.HasStorage("Quill", token));

        private static PublisherContents ReadPublisher(CompoundFile file, WordReaderOptions options, CancellationToken token) =>
            new(file.ReadStream("Contents", options.Package.MaximumPartBytes, token), options.MaximumBlocks, token);

        private static WordDocument ReadWord(CompoundFile file, WordReaderOptions options, CancellationToken token)
        {
            if (file.HasStream("WordDocument", token) || file.HasStream("EncryptionInfo", token) || file.HasStream("EncryptedPackage", token))
            { return BinaryWordReader.Read(file, options, token); }
            throw new NotSupportedException("No supported page document was found in the CFB container.");
        }
    }
}
