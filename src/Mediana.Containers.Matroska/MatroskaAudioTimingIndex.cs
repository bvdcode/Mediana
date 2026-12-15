// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Matroska
{
    /// <summary>Sample counts, presentation times and opening metadata stored in the packet index budget.</summary>
    internal class MatroskaAudioTimingIndex(int tracks) : IDisposable
    {
        private readonly MatroskaIndexTable<MatroskaAudioFrameTiming>?[] storage = new MatroskaIndexTable<MatroskaAudioFrameTiming>?[tracks];
        private readonly AudioStreamMetadata?[] metadata = new AudioStreamMetadata?[tracks];

        public MatroskaIndexTable<MatroskaAudioFrameTiming> AddStream(int stream, MatroskaIndexBudget budget)
        {
            MatroskaIndexTable<MatroskaAudioFrameTiming> entries = new(budget);
            storage[stream] = entries;
            return entries;
        }

        public MatroskaAudioFrameTiming? Get(int stream, long packet) => storage[stream]?.Get(checked((int)packet));

        public AudioStreamMetadata? GetMetadata(int stream) => metadata[stream];

        public void SetMetadata(int stream, AudioStreamMetadata? value) => metadata[stream] = value;

        public bool HasStream(int stream) => storage[stream] is { Count: > 0 };

        public void SetPresentationTime(int stream, long packet, in MatroskaAudioFrameTiming audio, MediaTimestamp timestamp)
        {
            int position = checked((int)packet);
            MatroskaIndexTable<MatroskaAudioFrameTiming> entries = storage[stream]!;
            entries.Set(position, audio with { PresentationTime = timestamp });
        }

        public void ValidatePacket(int stream, long packet, ReadOnlySpan<byte> data, MatroskaTrack track)
        {
            MatroskaAudioFrameTiming timing = storage[stream]!.Get(checked((int)packet));
            switch (track.CodecId)
            {
                case "A_DTS":
                    ValidateDtsPacket(data, timing);
                    return;
                case "A_OPUS":
                    if (data.Length != timing.FrameBytes || OpusPacketInfo.ReadTiming(data).SampleCount != timing.Samples)
                    {
                        throw new InvalidDataException("The Matroska Opus packet no longer matches its timing index.");
                    }
                    return;
                case "A_PCM/INT/LIT":
                case "A_PCM/INT/BIG":
                case "A_PCM/FLOAT/IEEE":
                case "A_VORBIS":
                case "A_FLAC":
                    if (data.Length != timing.FrameBytes)
                    {
                        throw new InvalidDataException("The Matroska audio packet no longer matches its timing index.");
                    }
                    return;
            }
            Ac3FrameHeader header = Ac3FrameHeader.Read(data);
            if (header.IsEnhanced != (track.CodecId == "A_EAC3") || header.FrameBytes != data.Length ||
                header.FrameBytes != timing.FrameBytes || header.SamplesPerFrame != timing.Samples ||
                header.SampleRate != timing.SampleRate || MatroskaAudioFrameTiming.GetIdentity(header) != timing.HeaderIdentity)
            {
                throw new InvalidDataException("The Matroska AC-3 syncframe no longer matches its index.");
            }
        }

        private static void ValidateDtsPacket(ReadOnlySpan<byte> data, MatroskaAudioFrameTiming timing)
        {
            DtsFrameHeader header = DtsFrameHeader.Read(data);
            if (header.FrameBytes > data.Length || data.Length != timing.FrameBytes || header.SampleRate != timing.SampleRate ||
                header.SamplesPerFrame != timing.Samples || MatroskaAudioFrameTiming.GetIdentity(header) != timing.HeaderIdentity)
            {
                throw new InvalidDataException("The Matroska DTS frame no longer matches its timing index.");
            }
        }

        public void Dispose()
        {
            foreach (MatroskaIndexTable<MatroskaAudioFrameTiming>? table in storage)
            {
                table?.Dispose();
            }
        }
    }
}
