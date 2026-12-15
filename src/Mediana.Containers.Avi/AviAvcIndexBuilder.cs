// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Avi
{
    internal class AviAvcIndexBuilder(IRandomAccessByteSource source, MediaBufferAllocator allocator, AviTrack track,
        bool coalesceHeaders)
    {
        public async ValueTask BuildAsync(CancellationToken token)
        {
            AviPacketIndex packets = track.Packets;
            if (packets.Count == 0) { return; }
            AvcParameterSets parameters = new(track.Stream.Configuration);
            using AviAvcHeaderProbe probe = new(source, allocator, coalesceHeaders);
            AvcPresentationIndex order = new(Publish);

            for (long index = 0; index < packets.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                AviPacketEntry packet = packets[index];
                parameters.BeginPacket();
                H264SliceTiming picture = await probe.ReadAsync(packets, index, parameters, token).ConfigureAwait(false);
                if (picture.Layout.IsField)
                {
                    throw new NotSupportedException("AVI AVC timing requires one frame picture per chunk.");
                }
                if (index == 0)
                {
                    EncodedStreamFormat format = parameters.LengthSize == 0 ? StreamFormats.AvcAnnexBAccessUnit : StreamFormats.Avc;
                    track.SetRepresentation(format, parameters.SaveOpening());
                }

                packets.Replace(index, packet with { KeyFrame = picture.IsIdr && parameters.CanRestart(picture) });
                order.Add(index, picture);
            }
            order.Complete();
            track.ChunkHeadersVerified = true;
        }

        private void Publish(long index, long presentationIndex)
        {
            AviPacketIndex packets = track.Packets;
            AviPacketEntry picture = packets[index];
            AviPacketEntry slot = packets[presentationIndex];
            track.DecodeTimeLead = Math.Max(track.DecodeTimeLead, checked(picture.Time - slot.Time));
            packets.Replace(index, picture with { PresentationTime = slot.Time, PresentationDuration = slot.Duration });
        }
    }
}
