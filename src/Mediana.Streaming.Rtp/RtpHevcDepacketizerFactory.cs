// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Receives RFC 7798 H265/90000 on a single RTP stream in decoding order.</summary>
    public class RtpHevcDepacketizerFactory : IRtpDepacketizerFactory
    {
        public IRtpDepacketizer? Create(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(allocator);
            if (payload.Kind != MediaKind.Video || payload.ClockRate != 90000 ||
                !payload.Encoding.Equals("H265", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            RtpFormatParameters parameters = new(payload.FormatParameters);
            if ((parameters.Get("tx-mode") is string mode && !mode.Equals("SRST", StringComparison.OrdinalIgnoreCase)) ||
                parameters.ReadNonnegative("sprop-max-don-diff") != 0)
            {
                return null;
            }

            ArrayBufferWriter<byte> configuration = new();
            AppendParameters(configuration, parameters.Get("sprop-vps"), 32);
            AppendParameters(configuration, parameters.Get("sprop-sps"), 33);
            AppendParameters(configuration, parameters.Get("sprop-pps"), 34);
            AppendParameters(configuration, parameters.Get("sprop-sei"), 39);
            EncodedStreamInfo stream = new(streamIndex, MediaKind.Video, HevcDecoderConfiguration.CodecId,
                StreamFormats.HevcAnnexBAccessUnit, new(1, payload.ClockRate), configuration.WrittenSpan);
            return new RtpHevcDepacketizer(stream, allocator);
        }

        private static void AppendParameters(ArrayBufferWriter<byte> output, string? items, int type)
        {
            if (items is null)
            {
                return;
            }
            foreach (Range range in items.AsSpan().Split(','))
            {
                ReadOnlySpan<char> encoded = items.AsSpan(range);
                Span<byte> target = output.GetSpan(checked(4 + encoded.Length));
                Span<byte> nal = target[4..];
                if (!Convert.TryFromBase64Chars(encoded, nal, out int length) || length <= HevcNalHeader.Length)
                {
                    throw new InvalidDataException("Invalid HEVC RTP parameter-set encoding.");
                }
                int actual = HevcNalHeader.Read(nal[..length]).Type;
                if (actual != type && !(type == 39 && actual == 40))
                {
                    throw new InvalidDataException("The HEVC RTP parameter has the wrong NAL type.");
                }
                target[..4].Clear();
                target[3] = 1;
                output.Advance(4 + length);
            }
        }
    }
}
