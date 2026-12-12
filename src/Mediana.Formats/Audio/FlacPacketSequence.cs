// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Formats.Audio
{
    internal class FlacPacketSequence(int streamIndex, FlacConfiguration configuration)
    {
        private readonly TimeBase clock = new(1, configuration.SampleRate);
        private MediaTimestamp? origin;
        private long frames;
        private bool? variableBlocks;
        private bool finalBlock;

        internal long Samples { get; private set; }

        internal FlacFrameHeader Validate(MediaPacket packet, out long end)
        {
            if (packet.StreamIndex != streamIndex || packet.PresentationTime is not MediaTimestamp time ||
                packet.DecodeTime is MediaTimestamp decode && decode != time || packet.Duration is not MediaDuration duration)
            {
                throw new InvalidDataException("A FLAC packet requires its stream index, presentation time and duration.");
            }
            MediaTimestamp start = origin ?? time;
            TimeBase common = TimeBase.Common(clock, start.TimeBase, time.TimeBase);
            long relative = checked(time.Rescale(common, TimestampRounding.TowardZero).Value -
                start.Rescale(common, TimestampRounding.TowardZero).Value);
            if (new MediaTimestamp(relative, common) != new MediaTimestamp(Samples, clock) ||
                !FlacFrameHeader.TryRead(packet.Data.Span, configuration, out FlacFrameHeader frame) ||
                packet.Data.Length - frame.ByteLength < 3 ||
                new MediaTimestamp(duration.Value, duration.TimeBase) != new MediaTimestamp(frame.BlockSize, clock))
            {
                throw new InvalidDataException("FLAC packets must contain a frame on a contiguous sample clock.");
            }
            if (frame.Number != (frame.VariableBlockSize ? Samples : frames) || finalBlock ||
                variableBlocks is bool variable && variable != frame.VariableBlockSize)
            {
                throw new InvalidDataException("The FLAC frame numbering or blocking strategy is inconsistent.");
            }
            end = checked(Samples + frame.BlockSize);
            if (configuration.TotalSamples != 0 && end > configuration.TotalSamples)
            {
                throw new InvalidDataException("The FLAC frame exceeds the declared sample count.");
            }
            return frame;
        }

        internal void Advance(MediaTimestamp? time, FlacFrameHeader frame, long end)
        {
            origin ??= time;
            variableBlocks ??= frame.VariableBlockSize;
            int minimum = frame.VariableBlockSize ? configuration.MinimumBlockSize : configuration.MaximumBlockSize;
            finalBlock = frame.BlockSize < minimum;
            Samples = end;
            frames++;
        }

        internal void ValidateComplete()
        {
            if (frames == 0 || configuration.TotalSamples != 0 && configuration.TotalSamples != Samples)
            {
                throw new InvalidDataException("The FLAC sample count differs from the stream declaration or is empty.");
            }
        }
    }
}
