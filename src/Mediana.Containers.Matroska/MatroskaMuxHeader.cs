// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaMuxHeader
    {
        internal const uint CuesId = 0x1C53BB6B;
        private const uint SegmentInfoId = 0x1549A966;
        private const uint TracksId = 0x1654AE6B;

        internal long SegmentSizeOffset { get; private set; }
        internal long SegmentStart { get; private set; }
        internal long DurationOffset { get; private set; }
        internal long CuesPositionOffset { get; private set; }

        internal void Write(EbmlOutput ebml, long origin, IEnumerable<MatroskaMuxTrack> streams, bool webm, bool indexed, ulong scale)
        {
            int header = ebml.BeginMaster(0x1A45DFA3);
            ebml.WriteUnsigned(0x4286, 1); // EBMLVersion.
            ebml.WriteUnsigned(0x42F7, 1); // EBMLReadVersion.
            ebml.WriteUnsigned(0x42F2, 4); // EBMLMaxIDLength.
            ebml.WriteUnsigned(0x42F3, 8); // EBMLMaxSizeLength.
            ebml.WriteText(0x4282, webm ? "webm" : "matroska");
            ebml.WriteUnsigned(0x4287, 4); // DocTypeVersion.
            ebml.WriteUnsigned(0x4285, 2); // DocTypeReadVersion.
            ebml.EndMaster(header);

            SegmentSizeOffset = checked(origin + ebml.BeginOpenMaster(0x18538067));
            int segmentData = ebml.Position;
            SegmentStart = checked(origin + segmentData);
            int tracksPosition = 0;
            if (indexed)
            {
                int seekHead = ebml.BeginMaster(0x114D9B74);
                int infoPosition = WriteSeek(ebml, SegmentInfoId);
                tracksPosition = WriteSeek(ebml, TracksId);
                CuesPositionOffset = checked(origin + WriteSeek(ebml, CuesId));
                ebml.EndMaster(seekHead);
                ebml.PatchWord(infoPosition, (ulong)(ebml.Position - segmentData));
            }
            int info = ebml.BeginMaster(SegmentInfoId);
            ebml.WriteUnsigned(0x2AD7B1, scale);
            ebml.WriteText(0x4D80, "Mediana");
            ebml.WriteText(0x5741, "Mediana");
            if (indexed) { DurationOffset = checked(origin + ebml.ReserveWord(0x4489)); }
            ebml.EndMaster(info);

            if (indexed) { ebml.PatchWord(tracksPosition, (ulong)(ebml.Position - segmentData)); }
            int tracks = ebml.BeginMaster(TracksId);
            foreach (MatroskaMuxTrack stream in streams)
            {
                int track = ebml.BeginMaster(0xAE);
                ebml.WriteUnsigned(0xD7, (ulong)stream.Number);
                ebml.WriteUnsigned(0x73C5, (ulong)stream.Number);
                ebml.WriteUnsigned(0x83, stream is MatroskaMuxVideo ? 1UL : 2UL);
                ebml.WriteUnsigned(0x9C, 0);
                ebml.WriteText(0x86, stream.Codec);
                if (!stream.Configuration.IsEmpty) { ebml.WriteBinary(0x63A2, stream.Configuration.Span); }
                stream.WriteSettings(ebml, webm);
                ebml.EndMaster(track);
            }
            ebml.EndMaster(tracks);
        }

        private static int WriteSeek(EbmlOutput ebml, uint id)
        {
            int seek = ebml.BeginMaster(0x4DBB);
            Span<byte> target = stackalloc byte[sizeof(uint)];
            BinaryPrimitives.WriteUInt32BigEndian(target, id);
            ebml.WriteBinary(0x53AB, target);
            int position = ebml.ReserveWord(0x53AC);
            ebml.EndMaster(seek);
            return position;
        }
    }
}
