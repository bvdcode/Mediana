// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Av1;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Images.Heif.Container
{
    internal class AvifImageItemDecoder(MediaBufferAllocator allocator, ChromaUpsamplingFilter filter)
    {
        private const int UnspecifiedMatrix = 1;
        private const int UnspecifiedChromaLocation = 2;
        private int warnings;

        internal RgbaImage Decode(ReadOnlyMemory<byte> encoded, ImageProperties properties, ImageCrop crop,
            ColorEncoding? containerColor, IccColorDescription? icc, bool alpha, PixelBufferScope buffers,
            Memory<byte> destination, CancellationToken cancellationToken)
        {
            if (properties.Av1Configuration is null)
            {
                throw new InvalidDataException("The AVIF item is missing its AV1 configuration.");
            }
            Av1SequenceHeader sequence = ReadSequence(encoded.Span, cancellationToken);
            ReadOnlySpan<byte> depths = properties.PixelDepths.Span;
            if (!depths.IsEmpty && (depths.Length != (sequence.Monochrome ? 1 : 3) || depths.ContainsAnyExcept((byte)sequence.BitDepth)))
            {
                throw new InvalidDataException("AVIF pixel information disagrees with the AV1 sequence.");
            }
            if (alpha && (!sequence.Monochrome || !sequence.FullRange))
            {
                throw new InvalidDataException("AVIF alpha must be monochrome and full-range.");
            }
            EncodedStreamInfo stream = new(0, MediaKind.Video, "av1", StreamFormats.Av1, TimeBase.TimeSpanTicks, properties.Av1ConfigurationBytes.Span);
            Av1Configuration configuration = Av1Configuration.Read(stream);
            if (configuration.Sequence is Av1SequenceHeader declared && declared != sequence)
            {
                throw new InvalidDataException("The AVIF item and its configuration have different AV1 sequence headers.");
            }
            using Av1Decoder decoder = new(stream, allocator, configuration, outputAllSpatialLayers: false,
                maximumPicturePixels: checked(properties.Width * properties.Height));
            decoder.TrySend(encoded.Span, cancellationToken);
            CodecOutput<VideoFrame> result = decoder.Receive(cancellationToken);
            if (result.Status != CodecOutputStatus.Available)
            {
                throw new InvalidDataException("The AVIF item contains no displayable AV1 picture.");
            }
            using VideoFrame frame = result.Value;
            if (frame.Format.Width != properties.Width || frame.Format.Height != properties.Height)
            {
                throw new InvalidDataException("The AVIF picture disagrees with its spatial extents.");
            }
            ColorEncoding color = containerColor ?? new(sequence.ColorPrimaries, sequence.TransferCharacteristics,
                sequence.MatrixCoefficients, sequence.FullRange);
            ChromaLocation location = frame.Format.Color.ChromaLocation;
            if (!alpha && !sequence.Monochrome && color.Matrix == 2)
            {
                Interlocked.Or(ref warnings, UnspecifiedMatrix);
            }
            if (!alpha && !sequence.Monochrome && (!sequence.FullChromaWidth || !sequence.FullChromaHeight) && location == ChromaLocation.Unspecified)
            {
                location = ChromaLocation.Center;
                Interlocked.Or(ref warnings, UnspecifiedChromaLocation);
            }
            Memory<byte> pixels = buffers.Allocate(checked(crop.Width * crop.Height * 4), destination);
            AvifPictureRenderer.Render(frame, crop, color, sequence.BitDepth, alpha, location, filter, pixels.Span, cancellationToken);
            return new(crop.Width, crop.Height, pixels, new ImageColorInformation(color.Primaries, color.Transfer, icc));
        }

        internal void ReportWarnings(Action<string>? report)
        {
            if ((warnings & UnspecifiedMatrix) != 0) { report?.Invoke("AVIF YCbCr matrix is unspecified. BT.601 coefficients were used."); }
            if ((warnings & UnspecifiedChromaLocation) != 0) { report?.Invoke("AVIF chroma location is unspecified. Centered chroma was assumed."); }
        }

        private static Av1SequenceHeader ReadSequence(ReadOnlySpan<byte> encoded, CancellationToken cancellationToken)
        {
            Mediana.Formats.Video.Av1ObuReader reader = new(encoded, allowImplicitFinalSize: true);
            Av1SequenceHeader? sequence = null;
            while (reader.TryRead(out int type, out ReadOnlySpan<byte> payload))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (type != 1) { continue; }
                if (sequence is not null) { throw new InvalidDataException("An AVIF item must contain exactly one AV1 sequence header."); }
                sequence = Av1SequenceHeader.Parse(payload, 0);
            }
            return sequence ?? throw new InvalidDataException("The AVIF item is missing its AV1 sequence header.");
        }
    }
}
