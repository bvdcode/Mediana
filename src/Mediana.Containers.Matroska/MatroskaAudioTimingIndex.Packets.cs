// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    internal partial class MatroskaAudioTimingIndex
    {
        private async ValueTask ReadPacketTimedStreamAsync(int stream, IRandomAccessByteSource source, MatroskaPacketIndex index,
            MatroskaTrack track, EncodedStreamInfo streamInfo, Memory<byte> prefix, CancellationToken token)
        {
            MatroskaAudioPacketSamples clock = new(streamInfo, track, token);
            metadata[stream] = clock.Metadata;
            int rate = clock.Metadata.SampleRate;
            long count = index.GetPacketCount(stream);
            if (count == 0)
            {
                return;
            }
            AllocateEntries(stream, index, count);
            int preceding = 0;
            for (int packet = 0; packet < count; packet++)
            {
                token.ThrowIfCancellationRequested();
                MatroskaPacketAddress address = index.Locate(stream, packet);
                MatroskaIndexedBlock block = index.GetBlock(address.BlockIndex);
                if (address.FrameIndex == 0)
                {
                    preceding = 0;
                }
                MatroskaFrameRange frame = index.GetFrame(block, address.FrameIndex);
                Memory<byte> packetHeader = prefix[..Math.Min(frame.Length, clock.PrefixBytes)];
                if (!packetHeader.IsEmpty)
                {
                    await source.ReadExactlyAtAsync(frame.Offset, packetHeader, token).ConfigureAwait(false);
                }
                int samples = clock.Read(packetHeader.Span, frame.Length);
                bool last = address.FrameIndex == block.FrameCount - 1;
                Entries(stream)[packet] = new(rate, samples, preceding, frame.Length, 0, last);
                preceding = checked(preceding + samples);
                if (last && MatroskaAudioPacketSamples.SupportsEndTrimming(streamInfo.Format) &&
                    index.GetExtensions(block)?.DiscardPaddingNanoseconds is > 0 and long padding)
                {
                    long paddingSamples = MatroskaAudioPacketSamples.ToSamples(padding, rate);
                    TrimBlock(Entries(stream), packet - address.FrameIndex, packet, preceding, paddingSamples);
                }
            }
        }

        private static void TrimBlock(Span<MatroskaAudioFrameTiming> entries, int first, int last,
            int blockSamples, long padSamples)
        {
            if (padSamples < -blockSamples || padSamples > blockSamples)
            {
                throw new InvalidDataException("Matroska audio discard padding exceeds its block duration.");
            }
            int start = Math.Max(0, -(int)padSamples);
            int end = blockSamples - Math.Max(0, (int)padSamples);
            for (int packet = first; packet <= last; packet++)
            {
                MatroskaAudioFrameTiming timing = entries[packet];
                int firstSample = Math.Clamp(start - timing.PrecedingSamples, 0, timing.Samples);
                int lastSample = Math.Clamp(end - timing.PrecedingSamples, 0, timing.Samples);
                if (lastSample - firstSample != timing.Samples)
                {
                    int discarded = firstSample == 0 ? timing.Samples - lastSample : -firstSample;
                    entries[packet] = timing with { DiscardedSamples = discarded };
                }
            }
        }
    }
}
