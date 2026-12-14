// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Streaming.Rtp
{
    internal class RtpLatmDepacketizer(EncodedStreamInfo stream, AacConfiguration configuration,
        RtpLatmConfiguration mount, bool inBandConfig, MediaBufferAllocator allocator) : IRtpDepacketizer
    {
        private readonly RtpAacEmission output = new(stream, configuration, 0, 0);
        private readonly RtpPayloadAssembly assembly = new(allocator);
        private MediaTimestamp? fragmentTime;
        private bool damaged;

        public EncodedStreamInfo Stream => stream;

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            if (timestamp != fragmentTime)
            {
                assembly.Clear();
                fragmentTime = timestamp;
                damaged = false;
            }
            else if (missingPackets != 0)
            {
                assembly.Clear();
                damaged = true;
            }

            if (!packet.Marker)
            {
                if (!damaged)
                {
                    assembly.Append(packet.Payload.Span);
                }
                return;
            }
            if (!damaged)
            {
                if (assembly.Length == 0)
                {
                    ReadElement(packet.Payload.Span, timestamp);
                }
                else
                {
                    assembly.Append(packet.Payload.Span);
                    ReadElement(assembly.Data, timestamp);
                    assembly.Clear();
                }
            }
            fragmentTime = null;
        }

        private void ReadElement(ReadOnlySpan<byte> body, MediaTimestamp timestamp)
        {
            RtpBitReader bits = new(body, checked(body.Length * 8));
            if (inBandConfig && bits.Read(1) == 0)
            {
                RtpLatmConfiguration current = RtpLatmConfiguration.Read(body, ref bits)
                    ?? throw new NotSupportedException("Unsupported in-band LATM stream configuration.");
                if (current.Subframes != mount.Subframes || !current.AudioSpecificConfig.AsSpan().SequenceEqual(mount.AudioSpecificConfig))
                {
                    throw new NotSupportedException("The RTP LATM configuration changed within the track.");
                }
            }

            if (mount.Subframes > 1)
            {
                RtpBitReader validation = bits;
                for (int subframe = 0; subframe < mount.Subframes; subframe++)
                {
                    validation.Skip(ReadLength(ref validation) * 8);
                }
                RequireEnd(ref validation);
            }
            for (int subframe = 0; subframe < mount.Subframes; subframe++)
            {
                int length = ReadLength(ref bits);
                using WritableMediaBuffer writable = allocator.Allocate(length);
                if ((bits.Position & 7) == 0)
                {
                    body.Slice(bits.Position / 8, length).CopyTo(writable.Span);
                    bits.Skip(length * 8);
                }
                else
                {
                    Span<byte> destination = writable.Span;
                    for (int i = 0; i < length; i++)
                    {
                        destination[i] = (byte)bits.Read(8);
                    }
                }
                if (mount.Subframes == 1)
                {
                    RequireEnd(ref bits);
                }
                using MediaBuffer payload = writable.Publish();
                output.Add(payload, timestamp, subframe);
            }
        }

        private static void RequireEnd(ref RtpBitReader bits)
        {
            if (bits.Remaining >= 8 || bits.Read(bits.Remaining) != 0)
            {
                throw new InvalidDataException("The LATM audio mux element has unexpected trailing data.");
            }
        }

        private static int ReadLength(ref RtpBitReader bits)
        {
            int length = 0;
            int segment;
            do
            {
                segment = bits.Read(8);
                length = checked(length + segment);
            }
            while (segment == 255);
            if (length == 0 || length > bits.Remaining / 8)
            {
                throw new InvalidDataException("The LATM access unit length is invalid.");
            }
            return length;
        }

        public MediaPacket? Read() => output.Read();

        public void Dispose()
        {
            assembly.Dispose();
            output.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
