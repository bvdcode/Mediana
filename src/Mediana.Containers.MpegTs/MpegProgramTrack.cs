// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.MpegTs
{
    internal class MpegProgramTrack(MpegSystemsTrack track, bool selected) : IDisposable
    {
        private readonly List<MpegSystemsPacket> fragments = [];
        private MpegPayloadMap? payload;
        private MpegPictureScanner? video;
        private MpegSystemsMp2Index? audio;
        private WritableMediaBuffer? work;
        private long position;
        private int count;
        private bool opened;
        private int PrefixLength => Description.Stream.Kind == MediaKind.Video ? count : Math.Min(count, 64);

        public bool Selected { get; } = selected;
        public MpegSystemsTrack Description { get; } = track;

        public void Append(MpegSystemsPacket packet)
        {
            if (payload is null) { fragments.Add(packet); }
            else { payload.Append(packet); }
        }

        public async ValueTask ReadAsync(MpegSystemsPacket packet, MpegProgramWindow source,
            MediaBufferAllocator allocator, CancellationToken token)
        {
            Append(packet);
            foreach (MpegPayloadRange range in packet.Ranges)
            {
                int consumed = 0;
                while (consumed < range.Length && NeedsData)
                {
                    ReadOnlyMemory<byte> block = await source.ReadAsync(range.Offset + consumed, 1, token).ConfigureAwait(false);
                    int length = Math.Min(block.Length, range.Length - consumed);
                    Consume(block.Span[..length], allocator);
                    consumed += length;
                }
            }
        }

        private bool NeedsData => Selected && (!opened || payload is not null);

        public void Consume(ReadOnlySpan<byte> block, MediaBufferAllocator allocator)
        {
            if (!NeedsData) { return; }
            work ??= allocator.Allocate(Description.Stream.Kind == MediaKind.Video ? MpegSystemsTrack.OpeningBytes : Mp2FrameHeader.MaximumIndexedFrameBytes);
            while (!block.IsEmpty)
            {
                int copy = Math.Min(block.Length, work.Memory.Length - count);
                block[..copy].CopyTo(work.Span[count..]);
                block = block[copy..];
                count += copy;
                if (count == work.Memory.Length)
                {
                    ProcessWindow(final: false);
                    if (!NeedsData) { return; }
                }
            }
        }

        private void ProcessWindow(bool final)
        {
            Span<byte> data = work!.Span[..count];
            if (!opened)
            {
                Description.ReadFrameMetadata(data[..PrefixLength]);
                opened = true;
                EncodedStreamFormat format = Description.Stream.Format;
                if (format == StreamFormats.Mpeg1Video || format == StreamFormats.Mpeg2Video)
                {
                    payload = new();
                    video = new(format == StreamFormats.Mpeg2Video);
                }
                else if (format == StreamFormats.Mp2ByteStream)
                {
                    payload = new();
                    audio = new(Description);
                }
                else { return; }
                foreach (MpegSystemsPacket fragment in fragments) { payload.Append(fragment); }
                fragments.Clear();
            }
            if (payload is null) { return; }
            int advance = video is not null ? video.Scan(data, position, final) : audio!.Scan(payload, data, position, final);
            data[advance..].CopyTo(data);
            count -= advance;
            position += advance;
        }

        public MpegSystemsTrackIndex Complete(bool partial, CancellationToken token)
        {
            if (work is not null) { ProcessWindow(final: !partial); }
            if (video is not null) { return MpegSystemsVideoIndex.Build(payload!, Description, video.Complete(payload!, partial, token), token); }
            if (audio is not null) { return audio.Complete(partial); }
            if (work is not null)
            {
                Description.ReadPacketMetadata(work.Span[..PrefixLength]);
            }
            return new(fragments);
        }

        public void Dispose()
        {
            work?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
