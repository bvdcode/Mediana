// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;

namespace Mediana.Containers.MpegTs
{
    internal class MpegProgramTracks(ContainerStreamSelection? selection)
    {
        private readonly Dictionary<int, MpegProgramTrack> tracks = [];
        private readonly Dictionary<int, int> streamTypes = [];
        private bool selected;
        private int lastKey;
        private MpegProgramTrack? lastTrack;

        public Dictionary<int, MpegProgramTrack>.ValueCollection Values => tracks.Values;
        public int Count => tracks.Count;

        public MpegProgramTrack? GetTrack(int key, ReadOnlySpan<byte> prefix, out int skip)
        {
            skip = 0;
            if (key == 0xbd)
            {
                if (prefix.Length < 4) { return null; }
                skip = 4;
                key = key << 8 | prefix[0];
            }
            if (lastKey == key && lastTrack is not null) { return lastTrack; }
            lastTrack = tracks.GetValueOrDefault(key) ?? AddTrack(key);
            lastKey = key;
            return lastTrack;
        }

        private MpegProgramTrack? AddTrack(int key)
        {
            MediaKind kind;
            string? codec;
            string framing;
            if (key >> 8 == 0xbd)
            {
                (codec, framing) = (key & 0xff) switch
                {
                    >= 0x80 and <= 0x87 => ("ac3", "ac3.syncframes"),
                    >= 0x88 and <= 0x8f => ("dts", "dts.syncframes"),
                    _ => (null, string.Empty)
                };
                kind = MediaKind.Audio;
            }
            else if (key >= 0xe0)
            {
                kind = MediaKind.Video;
                (codec, framing) = streamTypes.GetValueOrDefault(key) switch
                {
                    0x01 => ("mpeg1video", "mpeg1.video"),
                    0x10 => ("mpeg4-visual", "mpeg4.visual"),
                    0x1b => ("h264", "avc.annex-b"),
                    0x24 => ("hevc", "hevc.annex-b"),
                    0x02 => ("mpeg2video", "mpeg.video"),
                    _ => ("mpeg-video", "mpeg.video")
                };
            }
            else
            {
                kind = MediaKind.Audio;
                (codec, framing) = streamTypes.GetValueOrDefault(key) switch
                {
                    0x0f => ("aac", "aac.adts"),
                    0x11 => ("aac", "aac.latm"),
                    _ => ("mpeg-audio", "mpeg.audio")
                };
            }
            if (codec is null) { return null; }
            int index = tracks.Count;
            bool include = selection is null || !selected && kind == selection.Kind &&
                (selection.StreamIndex is null || index == selection.StreamIndex);
            selected |= include;
            MpegProgramTrack track = new(new(index, kind, codec, framing), include);
            tracks.Add(key, track);
            return track;
        }

        public void ReadProgramMap(ReadOnlySpan<byte> map)
        {
            if (map.Length < 10) { throw new InvalidDataException("Truncated MPEG program stream map."); }
            if ((map[0] & 0x80) == 0) { return; }
            int start = 4 + BinaryPrimitives.ReadUInt16BigEndian(map[2..]);
            if (start > map.Length - 6) { throw new InvalidDataException("Invalid MPEG program stream map descriptors."); }
            int size = BinaryPrimitives.ReadUInt16BigEndian(map[start..]);
            int position = start + 2;
            int end = position + size;
            if (end != map.Length - 4) { throw new InvalidDataException("Invalid MPEG program stream map length."); }
            while (position < end)
            {
                if (end - position < 4) { throw new InvalidDataException("Truncated MPEG program stream map entry."); }
                int descriptors = BinaryPrimitives.ReadUInt16BigEndian(map[(position + 2)..]);
                if (descriptors > end - position - 4)
                {
                    throw new InvalidDataException("MPEG program stream map entry exceeds its declared length.");
                }
                if (tracks.ContainsKey(map[position + 1]) &&
                    streamTypes.GetValueOrDefault(map[position + 1]) != map[position])
                {
                    throw new NotSupportedException("The MPEG program stream map changes an active stream type.");
                }
                streamTypes[map[position + 1]] = map[position];
                position += 4 + descriptors;
            }
        }
    }
}
