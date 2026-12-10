// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Hevc
{
    /// <summary>Decodes progressive HEVC Main, Main 10 and supported Range Extensions pictures from length-prefixed
    /// access units or Annex B fragments. Output preserves native 8-, 10-, 12-, 14- and 16-bit samples, conformance cropping,
    /// color labels, SAR and packet timing.</summary>
    public class HevcDecoderFactory : IVideoDecoderFactory, IRandomAccessDecoderFactory
    {
        private readonly HevcDecoderOptions options;

        public HevcDecoderFactory(HevcDecoderOptions? options = null)
        {
            this.options = options ?? new(); this.options.Validate();
        }

        public string ImplementationId => "mediana.hevc";
        public string CodecId => "hevc";

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId) { return "The stream is not HEVC video."; }
            if (stream.Format == StreamFormats.HevcAnnexB)
            {
                return HevcConfiguration.ReadAnnexB(stream.Configuration, options).GetUnsupportedReason(requirePictureParameters: false);
            }
            return StreamFormats.Hevc.GetUnsupportedReason(stream.Format) ??
                HevcConfiguration.Read(stream.Configuration, options).GetUnsupportedReason();
        }

        /// <summary>Returns independently owned frames in display order. Calls must not overlap.
        /// Reset restores the original parameter sets and requires a new IRAP picture; failure or cancellation requires Reset or disposal.</summary>
        public IMediaCodec<MediaPacket, VideoFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(stream); ArgumentNullException.ThrowIfNull(allocator);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId) { throw new NotSupportedException("The stream is not HEVC video."); }
            bool annexB = stream.Format == StreamFormats.HevcAnnexB;
            if (!annexB)
            {
                StreamFormats.Hevc.Require(stream.Format);
            }
            HevcConfiguration configuration = annexB ? HevcConfiguration.ReadAnnexB(stream.Configuration, options) :
                HevcConfiguration.Read(stream.Configuration, options);
            string? reason = configuration.GetUnsupportedReason(requirePictureParameters: !annexB);
            if (reason is not null) { throw new NotSupportedException(reason); }
            HevcDecoder decoder = new(stream.StreamIndex, configuration, options, allocator, stream.ColorDescription, stream.AspectRatioDescription);
            return annexB ? new StartCodeVideoDecoder(new(stream.StreamIndex, allocator, Classify), decoder) : decoder;
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream) => new HevcRandomAccessInspector(stream, options);

        private static StartCodeUnitKind Classify(ReadOnlySpan<byte> unit)
        {
            if (unit.Length < HevcNalHeader.Length)
            {
                return StartCodeUnitKind.Incomplete;
            }
            if (!HevcNalHeader.TryRead(unit, out HevcNalHeader header))
            {
                throw new InvalidDataException("Invalid HEVC Annex B NAL header.");
            }
            if (header.Layer != 0)
            {
                throw new UnsupportedHevcFeatureException("multilayer HEVC");
            }
            if (header.IsVcl)
            {
                if (unit.Length <= HevcNalHeader.Length)
                {
                    return StartCodeUnitKind.Incomplete;
                }
                return (unit[HevcNalHeader.Length] & 128) != 0 ? StartCodeUnitKind.Picture : StartCodeUnitKind.PictureContinuation;
            }
            return header.StartsAccessUnit ? StartCodeUnitKind.NextPicturePrefix : StartCodeUnitKind.Other;
        }
    }
}
