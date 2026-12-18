// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Codecs.Av1
{
    /// <summary>Decodes AV1 Main, High and Professional intra and inter pictures at eight, ten and twelve bits.
    /// An access unit may contain hidden references and one visible picture per spatial layer of the selected operating point.
    /// Monochrome, YUV and planar RGB outputs preserve native samples, color labels, render aspect ratio and packet timing.
    /// Optional reconstruction tools outside this coverage fail explicitly.
    /// Input packets are borrowed; output frames own independent buffer leases. Calls must not overlap.</summary>
    public class Av1DecoderFactory : IVideoDecoderFactory, IRandomAccessDecoderFactory
    {
        private readonly Av1DecoderOptions options;

        public Av1DecoderFactory() : this(new()) { }

        public Av1DecoderFactory(Av1DecoderOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentOutOfRangeException.ThrowIfNegative(options.OperatingPointIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(options.OperatingPointIndex, 32);
            this.options = options;
        }

        public string ImplementationId => "mediana.av1";
        public string CodecId => "av1";

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            _ = ReadConfiguration(stream, out string? reason);
            return reason;
        }

        private Av1Configuration? ReadConfiguration(EncodedStreamInfo stream, out string? reason)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                reason = "The stream is not AV1 video.";
                return null;
            }
            if (stream.Format != StreamFormats.Av1Elementary && stream.Format != StreamFormats.Av1InBand &&
                StreamFormats.Av1.GetUnsupportedReason(stream.Format) is string formatReason)
            {
                reason = formatReason;
                return null;
            }
            return Av1Configuration.Read(stream, options.OperatingPointIndex, out reason);
        }

        private Av1Configuration RequireConfiguration(EncodedStreamInfo stream) =>
            ReadConfiguration(stream, out string? reason) ?? throw new NotSupportedException(reason);

        /// <summary>Recognizes complete reference refreshes at the first coded picture of an access unit.
        /// Hidden reference pictures remain part of the access unit and are decoded before its visible picture.</summary>
        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            Av1Configuration configuration = RequireConfiguration(stream);
            return new Av1RandomAccessInspector(stream.StreamIndex, configuration);
        }

        /// <summary>Creates a decoder for a version-one av1C record, an opening sequence header or in-band configuration.
        /// Reset restores the original configuration; failure or input cancellation requires reset or disposal.</summary>
        public IMediaCodec<MediaPacket, VideoFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            return new Av1Decoder(stream, allocator, RequireConfiguration(stream), options.OutputAllSpatialLayers);
        }
    }
}
