// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    /// <summary>Decodes AVC length-prefixed packets containing a complete picture.
    /// Reconstructs CAVLC and CABAC I/P/B pictures with 4x4 and 8x8 transforms and SPS/PPS scaling lists.
    /// Decodes Extended-profile SP and SI slices.
    /// Supports CAVLC slice groups and arbitrary slice order where allowed by the declared profile.
    /// Outputs 8-bit and 10-bit planar monochrome, 4:2:0, 4:2:2 or 4:4:4 samples, with frame and field reconstruction.</summary>
    public class H264DecoderFactory : IVideoDecoderFactory, IIndependentVideoDecoderFactory
    {
        private const uint Avc1 = 0x31637661;
        private readonly H264DecoderOptions options;
        private readonly Action<string>? warningHandler;

        public H264DecoderFactory(H264DecoderOptions? options = null) : this(options, null)
        {
        }

        public H264DecoderFactory(H264DecoderOptions? options, Action<string>? warningHandler)
        {
            this.options = options ?? new H264DecoderOptions();
            this.options.Validate();
            this.warningHandler = warningHandler;
        }

        public string ImplementationId => "mediana.h264";
        public string CodecId => "h264";

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream) =>
            new H264RandomAccessInspector(stream, options);

        IRandomAccessInspector? IIndependentVideoDecoderFactory.CreateIndependentGroupInspector(EncodedStreamInfo stream)
        {
            if (warningHandler is not null)
            {
                return null;
            }
            H264Configuration configuration = H264Configuration.Parse(stream.Configuration.Span, options.HeaderLimits);
            return configuration.Sequences.Values.All(sequence => sequence.FrameMbsOnly)
                ? new H264RandomAccessInspector(stream, configuration, options, requirePriorOutput: true) : null;
        }

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                return "The stream is not H.264 video.";
            }
            string? formatReason = StreamFormats.Avc.GetUnsupportedReason(stream.Format);
            if (formatReason is not null)
            {
                return formatReason;
            }
            return H264Support.GetUnsupportedReason(H264Configuration.Parse(stream.Configuration.Span, options.HeaderLimits), options.ValidationMode);
        }

        /// <summary>Outputs owned cropped YUV surfaces with packet timing. Complementary fields form an interleaved frame
        /// with the leading field's timestamp and the sum of both durations. Unpaired fields remain single-field surfaces.
        /// Calls must not overlap. Cancellation or failure requires Reset or disposal.
        /// Reset restores the original AVC configuration and requires a new IDR picture.</summary>
        public IMediaCodec<MediaPacket, VideoFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentNullException.ThrowIfNull(allocator);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                throw new NotSupportedException("The stream is not H.264 video.");
            }
            StreamFormats.Avc.Require(stream.Format);
            H264Configuration configuration = H264Configuration.Parse(stream.Configuration.Span, options.HeaderLimits);
            string? reason = H264Support.GetUnsupportedReason(configuration, options.ValidationMode);
            if (reason is not null)
            {
                throw new NotSupportedException(reason);
            }
            return new H264Decoder(stream.StreamIndex, configuration, allocator, options, stream.ColorDescription,
                stream.AspectRatioDescription, warningHandler)
            {
                HasOneFramePerPacket = stream.CodecFourCc == Avc1 && configuration.Sequences.Count > 0 &&
                    configuration.Sequences.Values.All(sequence => sequence.FrameMbsOnly)
            };
        }
    }
}
