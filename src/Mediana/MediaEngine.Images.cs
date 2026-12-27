// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Decodes one registered image, document page or animation frame.
        /// Borrows the source; random access preserves its sequential position. Sequential input is consumed on failure.
        /// Encoded input, probe, growth buffers and output frame share the allocator; codec workspace has separate module limits.</summary>
        public async ValueTask<VideoFrame> DecodeImageAsync(IByteSource source, MediaBufferAllocator allocator,
            ImageDecodeRequest? request = null, ImageOpenOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            (ImageDecodeRequest decodeRequest, ImageOpenOptions openOptions, int probeLength) =
                PrepareImageDecode(request, options, cancellationToken);
            using WritableMediaBuffer writable = allocator.Allocate(Math.Min(probeLength, openOptions.MaxInputBytes));
            int read = await MediaInputProbe.ReadAsync(source, writable.Memory, cancellationToken).ConfigureAwait(false);
            IImageDecoder? opening = FindConfiguredImageDecoder(writable.Memory.Span[..read],
                source.Length ?? (read < writable.Memory.Length ? read : null), openOptions);
            ValidateImageRequest(opening, decodeRequest);
            using MediaBuffer prefix = writable.Publish();
            await using IByteSource replay = MediaInputProbe.Replay(source, prefix, read);
            using MediaBuffer input = await EncodedImageInput.ReadAsync(replay, openOptions.MaxInputBytes, allocator, cancellationToken).ConfigureAwait(false);
            _ = SelectImageDecoder(input.Memory.Span[..Math.Min(probeLength, input.Memory.Length)],
                input.Memory.Length, decodeRequest, openOptions);
            return await DecodeConfiguredImageAsync(input.Memory, decodeRequest, allocator, openOptions, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Decodes complete encoded bytes without copying them into another input/probe buffer.
        /// Borrows the exact supplied memory until completion; the caller keeps it alive and unmodified.
        /// The returned frame owns independent storage. Existing encoded storage belongs to its original allocation budget.
        /// Recognition, feature selection and byte limits are the same as for byte-source input.</summary>
        public ValueTask<VideoFrame> DecodeImageAsync(ReadOnlyMemory<byte> encoded, MediaBufferAllocator allocator,
            ImageDecodeRequest? request = null, ImageOpenOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            (ImageDecodeRequest decodeRequest, ImageOpenOptions openOptions, int probeLength) =
                PrepareImageDecode(request, options, cancellationToken);
            if (encoded.Length > openOptions.MaxInputBytes)
            {
                throw new NotSupportedException("The encoded image exceeds the configured input byte limit.");
            }
            _ = SelectImageDecoder(encoded.Span[..Math.Min(probeLength, encoded.Length)], encoded.Length,
                decodeRequest, openOptions);
            return DecodeConfiguredImageAsync(encoded, decodeRequest, allocator, openOptions, cancellationToken);
        }

        private (ImageDecodeRequest Request, ImageOpenOptions Options, int ProbeLength) PrepareImageDecode(
            ImageDecodeRequest? request, ImageOpenOptions? options, CancellationToken cancellationToken)
        {
            ImageOpenOptions openOptions = options ?? new ImageOpenOptions();
            ImageDecodeRequest decodeRequest = request ?? new ImageDecodeRequest();
            int probeLength = GetImageProbeLength(openOptions, cancellationToken);
            return (decodeRequest, openOptions, probeLength);
        }

        private IImageDecoder SelectImageDecoder(ReadOnlySpan<byte> prefix, long? encodedLength,
            ImageDecodeRequest request, ImageOpenOptions options)
        {
            IImageDecoder decoder = FindConfiguredImageDecoder(prefix, encodedLength, options)
                ?? throw new NotSupportedException("No registered image decoder recognizes the input.");
            request.Validate(decoder.Features);
            return decoder;
        }

        private static void ValidateImageRequest(IImageDecoder? decoder, ImageDecodeRequest request)
        {
            if (decoder is not null)
            {
                request.Validate(decoder.Features);
            }
        }

        private int GetImageProbeLength(ImageOpenOptions options, CancellationToken token)
        {
            options.Validate();
            token.ThrowIfCancellationRequested();
            if (imageDecoders.Length == 0)
            {
                throw new NotSupportedException("No image decoders are registered.");
            }
            int probeLength = options.DecoderImplementationId is string id ? imageContext.GetDecoder(id).ProbeLength : ImageProbeLength;
            if (probeLength > options.MaxProbeBytes)
            {
                throw new NotSupportedException("Registered image recognition exceeds the configured probe byte limit.");
            }
            return probeLength;
        }

        private IImageDecoder? FindConfiguredImageDecoder(ReadOnlySpan<byte> prefix, long? length, ImageOpenOptions options) =>
            options.DecoderImplementationId is string id ? imageContext.GetDecoder(id) : FindImageDecoder(prefix, length);

        private ValueTask<VideoFrame> DecodeConfiguredImageAsync(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, ImageOpenOptions options, CancellationToken token) =>
            options.DecoderImplementationId is string id ? imageContext.DecodeUsingAsync(id, encoded, request, allocator, token)
                : imageContext.DecodeAsync(encoded, request, allocator, token);

        /// <summary>Returns the uniquely recognized image implementation, or null. The prefix may be shorter than
        /// ImageProbeLength at EOF. Recognition does not validate the complete file; ambiguity throws.</summary>
        public string? RecognizeImage(ReadOnlySpan<byte> prefix, long? encodedLength = null)
        {
            if (encodedLength < prefix.Length) { throw new ArgumentOutOfRangeException(nameof(encodedLength)); }
            return FindImageDecoder(prefix, encodedLength)?.ImplementationId;
        }

        private IImageDecoder? FindImageDecoder(ReadOnlySpan<byte> prefix, long? encodedLength = null)
            => imageContext.FindDecoder(prefix, encodedLength);
    }
}
