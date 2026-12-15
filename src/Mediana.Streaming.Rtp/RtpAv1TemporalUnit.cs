// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal class RtpAv1TemporalUnit(MediaBufferAllocator allocator) : IDisposable
    {
        private readonly RtpPayloadAssembly assembly = new(allocator);
        private int fragment = -1;
        private int previousLength;
        private int fragmentLayer = -1;
        private bool skipFragment;
        private RtpAv1Sequence sequence;

        public bool InFragment => fragment >= 0 || skipFragment;

        public void Append(ref RtpAv1PayloadReader packet)
        {
            int layer = -1;
            while (packet.TryRead(out ReadOnlySpan<byte> element, out bool continues))
            {
                if (skipFragment || (!InFragment && ((element[0] >> 3) & 15) is 2 or 8))
                {
                    skipFragment = continues;
                    continue;
                }
                bool buffered = InFragment;
                if (continues || buffered)
                {
                    if (!buffered)
                    {
                        fragment = assembly.Length;
                        fragmentLayer = layer;
                    }
                    element.CopyTo(assembly.Reserve(element.Length, previousLength));
                    if (continues)
                    {
                        break;
                    }
                    element = assembly.Data[fragment..];
                }
                AppendObu(element, ref layer);
                fragment = -1;
            }
        }

        private void AppendObu(ReadOnlySpan<byte> element, ref int layer)
        {
            Av1ObuReader reader = new(element, allowImplicitFinalSize: true);
            if (!reader.TryRead(out int type, out ReadOnlySpan<byte> body) || reader.ByteOffset != element.Length)
            {
                throw new InvalidDataException("The AV1 OBU size disagrees with the RTP element length.");
            }
            if (reader.HasExtension)
            {
                int nextLayer = element[1];
                if ((layer >= 0 && layer != nextLayer) || (InFragment && fragmentLayer >= 0 && fragmentLayer != nextLayer))
                {
                    throw new InvalidDataException("An AV1 RTP packet mixes layers.");
                }
                layer = nextLayer;
            }
            sequence.Observe(type, body);
            int extra = (element[0] & 2) == 0 ? Av1ObuSize.Width(body.Length) : 0;
            if (!InFragment)
            {
                Av1ObuSize.WriteSizedObu(element, body, assembly.Reserve(checked(element.Length + extra), previousLength));
            }
            else if (extra != 0)
            {
                // Extending the assembly may replace its lease. Reacquire the element before shifting the payload.
                int original = element.Length;
                int bodyLength = body.Length;
                assembly.Reserve(extra);
                Span<byte> output = assembly.Data[fragment..];
                ReadOnlySpan<byte> input = output[..original];
                Av1ObuSize.WriteSizedObu(input, input[^bodyLength..], output);
            }
        }

        public MediaPacket? Finish(int streamIndex, MediaTimestamp time, bool needsKeyFrame)
        {
            if (InFragment || !sequence.HasFrame)
            {
                Clear();
                return null;
            }
            bool keyFrame = sequence.IsKeyFrame;
            if (needsKeyFrame && !keyFrame)
            {
                Clear();
                return null;
            }
            previousLength = assembly.Length;
            sequence = default;
            using WritableMediaBuffer buffer = assembly.Detach();
            return new MediaPacket(streamIndex, buffer, previousLength, time, isKeyFrame: keyFrame);
        }

        public void Clear()
        {
            assembly.Clear();
            skipFragment = false;
            fragment = -1;
            sequence = default;
        }

        public void Dispose()
        {
            assembly.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
