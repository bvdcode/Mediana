// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfTrack(int index, MxfEssence essence, MediaBufferAllocator allocator) : IDisposable
    {
        private long delay;
        internal MxfEssence Essence => essence;
        internal PagedIndex<MxfPacket> Packets { get; } = new(allocator);
        internal long Cursor { get; set; }
        internal MediaDuration Duration { get; private set; }
        internal long PayloadBytes { get; private set; }

        internal async ValueTask<EncodedStreamInfo> BuildAsync(IRandomAccessByteSource source, MxfTrackSource track,
            bool atom, CancellationToken token)
        {
            if (essence.Format is PcmSampleBlockFormat pcm)
            {
                IndexAudio(track.Elements, pcm, atom, token);
                return new(index, MediaKind.Audio, essence.Codec, pcm, essence.Clock, codedDuration: Duration);
            }
            MxfPictureIndex builder = new(Packets);
            (byte[] configuration, delay) = await builder.BuildAsync(track, essence, source, allocator, atom, token).ConfigureAwait(false);
            Duration = new(Packets.Count, essence.Clock);
            for (long i = 0; i < track.Elements.Count; i++)
            {
                PayloadBytes += track.Elements[i].Length;
            }
            return new(index, MediaKind.Video, essence.Codec, essence.Format, essence.Clock, configuration,
                VideoDisplayMatrix.Identity, Duration);
        }

        internal ContainerStreamInfo Describe(MediaDuration? declared)
        {
            FrameRate? rate = essence.Format is PcmSampleBlockFormat ? null : new(essence.Clock.Denominator, essence.Clock.Numerator);
            return new(index, declared, null, new(Packets.Count, PayloadBytes, Duration), null, null, rate, rate);
        }

        private void IndexAudio(PagedIndex<MxfExtent> elements, PcmSampleBlockFormat pcm, bool atom, CancellationToken token)
        {
            int stride = essence.IsD10Sound ? MxfD10Audio.BytesPerSample : pcm.BlockAlignment;
            int header = essence.IsD10Sound ? MxfD10Audio.HeaderSize : 0;
            int samplesPerPacket = atom ? Math.Max(1, pcm.SampleRate / 25) : int.MaxValue;
            long time = 0;
            for (long i = 0; i < elements.Count; i++)
            {
                MxfExtent element = elements[i];
                long bytes = element.Length - header;
                if (bytes <= 0 || bytes % stride != 0)
                {
                    throw new InvalidDataException("The MXF sound element contains an incomplete sample.");
                }
                long samples = bytes / stride;
                for (long first = 0; first < samples;)
                {
                    token.ThrowIfCancellationRequested();
                    int count = (int)Math.Min(samples - first, samplesPerPacket);
                    int length = checked(count * pcm.BlockAlignment);
                    Packets.Add(new(element.Offset + first * stride, length, time, count, true));
                    PayloadBytes = checked(PayloadBytes + length);
                    time = checked(time + count);
                    first += count;
                }
            }
            Duration = new(time, essence.Clock);
        }

        internal ContainerPacketTiming Timing(long position)
        {
            MxfPacket packet = Packets[position];
            long decodeTime = essence.Format is PcmSampleBlockFormat ? packet.Presentation : position - delay;
            return new(new(packet.Presentation, essence.Clock), new(decodeTime, essence.Clock),
                new(packet.Duration, essence.Clock), packet.Key);
        }

        public void Dispose() => Packets.Dispose();
    }
}
