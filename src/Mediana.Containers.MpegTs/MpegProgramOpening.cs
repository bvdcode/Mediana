// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats.Audio;

namespace Mediana.Containers.MpegTs
{
    internal class MpegProgramOpening(MediaBufferAllocator allocator) : IDisposable
    {
        private readonly Dictionary<MpegSystemsTrack, MediaBufferBuilder> partial = [];
        private readonly HashSet<MpegSystemsTrack> ready = [];
        private int? videoBound;
        private int? audioBound;
        private int videos;
        private int audios;

        public bool Complete => ready.Count > 0 && partial.Count == 0 && videos >= videoBound && audios >= audioBound;

        public void ReadSystemHeader(ReadOnlySpan<byte> data)
        {
            if (data.Length < 6) { throw new InvalidDataException("Truncated MPEG system header."); }
            audioBound = data[3] >> 2;
            videoBound = data[4] & 31;
        }

        public bool Observe(MpegSystemsTrack track, ReadOnlySpan<byte> data)
        {
            if (ready.Contains(track)) { return true; }
            if (!partial.TryGetValue(track, out MediaBufferBuilder? prefix))
            {
                if (HasHeader(track, data))
                {
                    Finish(track, data);
                    return true;
                }
                prefix = new(allocator);
                partial.Add(track, prefix);
            }
            int size = Math.Min(data.Length, MpegSystemsTrack.OpeningBytes - prefix.Length);
            data[..size].CopyTo(prefix.Append(size, size));
            if (!HasHeader(track, prefix.Written)) { return false; }
            Finish(track, prefix.Written);
            partial.Remove(track);
            prefix.Dispose();
            return true;
        }

        private static bool HasHeader(MpegSystemsTrack track, ReadOnlySpan<byte> data) =>
            data.Length >= MpegSystemsTrack.OpeningBytes || track.Stream.CodecId switch
            {
                "mpeg1video" or "mpeg2video" or "mpeg-video" =>
                    MpegVideoSequence.HasMpeg1ElementarySequence(data) || MpegVideoSequence.HasElementarySequence(data),
                "mpeg-audio" => data.Length >= Mp2FrameHeader.HeaderBytes,
                "ac3" => data.Length >= Ac3FrameHeader.HeaderBytes,
                "dts" => data.Length >= DtsFrameHeader.MaximumHeaderBytes,
                "aac" => data.Length >= AdtsFrameHeader.ByteLength,
                "h264" => !MpegSystemsTrack.ReadAvcSequence(data).IsEmpty,
                _ => true
            };

        private void Finish(MpegSystemsTrack track, ReadOnlySpan<byte> data)
        {
            track.ReadPacketMetadata(data);
            track.ReadFrameMetadata(data);
            ready.Add(track);
            if (track.Stream.Kind == MediaKind.Video) { videos++; }
            if (track.Stream.Kind == MediaKind.Audio) { audios++; }
        }

        public void CompleteHeaders()
        {
            foreach ((MpegSystemsTrack track, MediaBufferBuilder prefix) in partial)
            {
                Finish(track, prefix.Written);
            }
        }

        public void Dispose()
        {
            MediaResourceCleanup.DisposeAll(partial.Values);
            partial.Clear();
            GC.SuppressFinalize(this);
        }
    }
}
