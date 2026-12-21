// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Containers.Avi
{
    internal class AviTrack(EncodedStreamInfo stream, uint sampleSize, uint start, uint length, AviPacketIndex packets) : IDisposable
    {
        public EncodedStreamInfo Stream { get; private set; } = stream;
        public bool HasPresentationSlots { get; } = stream.Kind == MediaKind.Audio ||
            IsIntraVideo(stream.CodecId) || stream.CodecId is "h264" or "vp8" or "vp9" or MicrosoftMpeg4Configuration.Version3CodecId or
                MicrosoftMpeg4Configuration.Wmv2CodecId or Ffv1StreamConfiguration.CodecId;
        private bool Intra { get; } = IsIntraVideo(stream.CodecId);
        private static bool IsIntraVideo(string codec) => codec is "mjpeg" or DvFrameHeader.CodecId or HuffYuvConfiguration.CodecId or
            UtVideoConfiguration.CodecId or LagarithConfiguration.CodecId or FfvHuffConfiguration.CodecId;
        public TimeBase PresentationClock { get; set; } = stream.TimeBase;
        public long DecodeTimeLead { get; set; }
        public void SetConfiguration(ReadOnlySpan<byte> configuration) => SetRepresentation(Stream.Format, configuration);

        public void SetRepresentation(EncodedStreamFormat format, ReadOnlySpan<byte> configuration, VideoFormat? videoFormat = null)
        {
            Stream = new(Stream.StreamIndex, Stream.Kind, Stream.CodecId, format, Stream.TimeBase, configuration,
                Stream.DisplayMatrix, Stream.CodedDuration, Stream.ColorDescription, Stream.AspectRatioDescription)
            {
                CodecFourCc = Stream.CodecFourCc,
                VideoFormat = videoFormat
            };
        }
        public uint SampleSize { get; } = sampleSize;
        public long Start { get; private set; } = start;
        public MediaDuration DeclaredDuration { get; } = new(length, stream.TimeBase);
        public AviPacketIndex? AudioChunks { get; private set; }
        public long Time { get; private set; } = start;
        public long PayloadBytes { get; private set; }
        public long Cursor { get; set; }
        public bool ChunkHeadersVerified { get; set; }
        public bool IndexPackets { get; private set; } = true;
        public AviPacketIndex Packets { get; private set; } = packets;
        public AviChunk? Index { get; set; }
        public bool RebuiltFromMovie { get; set; }
        public byte[]? AvcOpening { get; set; }
        private EncodedStreamInfo? CachedAvcStream { get; set; }

        public void LeaveUnselected(EncodedStreamFormat nativeFormat)
        {
            SetRepresentation(nativeFormat, Stream.Configuration.Span);
            IndexPackets = false;
        }

        public void Add(long offset, uint size, uint chunkId, bool keyFrame, bool noTime)
        {
            if (!IndexPackets) { return; }
            if (size > int.MaxValue) { throw new NotSupportedException("An AVI packet exceeds the supported memory length."); }
            if (SampleSize != 0 && size % SampleSize != 0)
            {
                throw new InvalidDataException("An AVI packet contains an incomplete fixed-size sample.");
            }
            long duration = 0;
            if (!noTime)
            {
                duration = SampleSize == 0 ? 1 : size / SampleSize;
                if (size == 0 && Stream.Kind == MediaKind.Video) { duration = 1; }
            }
            if (size != 0)
            {
                if (Packets.Count != 0)
                {
                    AviPacketEntry previous = Packets[Packets.Count - 1];
                    if (offset - AviChunk.HeaderBytes < previous.Offset + previous.Length)
                    {
                        throw new InvalidDataException("AVI packet index entries must not overlap or move backwards within a stream.");
                    }
                }
                if (Intra && duration != 1)
                {
                    throw new NotSupportedException("An intra-frame AVI packet must contain one complete picture.");
                }
                Packets.Add(new(offset, Time, duration, (int)size, chunkId, keyFrame || Intra));
                PayloadBytes = checked(PayloadBytes + size);
            }
            else if (Stream.Kind == MediaKind.Video && Packets.Count != 0 && duration != 0)
            {
                Packets.ExtendLastDuration(duration);
            }
            Time = checked(Time + duration);
        }

        public void RestartIndex(MediaBufferAllocator allocator)
        {
            Packets.Dispose();
            Packets = new(allocator);
            Time = Start;
            PayloadBytes = 0;
            RebuiltFromMovie = false;
        }

        public void CopyRange(AviTrack input, long first, long exclusive, CancellationToken token)
        {
            if (first == exclusive) { return; }
            Start = input.Packets[first].Time;
            bool cached = input.CachedAvcStream is not null;
            long lead = 0;
            for (long index = first; index < exclusive; index++)
            {
                token.ThrowIfCancellationRequested();
                AviPacketEntry entry = input.Packets[index];
                if (cached && entry.PresentationTime is long display)
                {
                    lead = Math.Max(lead, checked(entry.Time - display));
                }
                else { cached = false; }
                Packets.Add(entry);
                PayloadBytes = checked(PayloadBytes + entry.Length);
                Time = checked(entry.Time + entry.Duration);
            }
            if (cached)
            {
                Stream = input.CachedAvcStream!;
                ChunkHeadersVerified = true;
                DecodeTimeLead = lead;
            }
        }

        public void RememberAvcTiming(AviTrack window, long first, CancellationToken token)
        {
            if (AvcOpening is null || !window.Stream.Configuration.Span.SequenceEqual(AvcOpening)) { return; }
            CachedAvcStream = window.Stream;
            for (long index = 0; index < window.Packets.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                AviPacketEntry entry = window.Packets[index];
                // The AVC reorder index omits identity mappings. Store them here to distinguish resolved slots.
                Packets.Replace(first + index, entry with
                {
                    PresentationTime = entry.PresentationTime ?? entry.Time,
                    PresentationDuration = entry.PresentationDuration ?? entry.Duration
                });
            }
        }

        public void SetPackets(AviPacketIndex replacement)
        {
            long payload = 0;
            for (long index = 0; index < replacement.Count; index++) { payload = checked(payload + replacement[index].Length); }
            Packets.Dispose(); Packets = replacement; PayloadBytes = payload;
        }

        public void SetAudioPackets(AviPacketIndex replacement, EncodedStreamInfo stream, long start, long end)
        {
            AudioChunks = Packets;
            Packets = replacement;
            Stream = stream;
            Start = start;
            Time = end;
            PresentationClock = stream.TimeBase;
        }

        public void Dispose()
        {
            try { Packets.Dispose(); }
            finally { AudioChunks?.Dispose(); }
        }
    }
}
