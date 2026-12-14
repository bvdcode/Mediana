// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Core.Audio
{
    /// <summary>Native-endian PCM storage with explicit channel order. Channel labels are unique within the layout.</summary>
    public class AudioFormat
    {
        public AudioFormat(int sampleRate, AudioSampleFormat sampleFormat, AudioStorageLayout layout,
            params string[] channels)
            : this(sampleRate, sampleFormat, layout, CopyChannels(channels))
        {
        }

        private AudioFormat(int sampleRate, AudioSampleFormat sampleFormat, AudioStorageLayout layout, IReadOnlyList<string> channels)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            SampleRate = sampleRate;
            SampleFormat = sampleFormat;
            Layout = layout;
            BytesPerSample = sampleFormat switch
            {
                AudioSampleFormat.Unsigned8 => 1,
                AudioSampleFormat.Signed16 => 2,
                AudioSampleFormat.Signed32 => 4,
                AudioSampleFormat.Float32 => 4,
                AudioSampleFormat.Float64 => 8,
                _ => throw new ArgumentOutOfRangeException(nameof(sampleFormat))
            };
            PlaneCount = layout switch
            {
                AudioStorageLayout.Interleaved => 1,
                AudioStorageLayout.Planar => channels.Count,
                _ => throw new ArgumentOutOfRangeException(nameof(layout))
            };
            Channels = channels;
        }

        public int SampleRate { get; }
        public AudioSampleFormat SampleFormat { get; }
        public AudioStorageLayout Layout { get; }
        public IReadOnlyList<string> Channels { get; }
        public int BytesPerSample { get; }
        public int PlaneCount { get; }

        internal AudioFormat WithStorage(AudioSampleFormat sampleFormat, AudioStorageLayout layout) =>
            SampleFormat == sampleFormat && Layout == layout ? this : new(SampleRate, sampleFormat, layout, Channels);

        private static IReadOnlyList<string> CopyChannels(string[] channels)
        {
            ArgumentNullException.ThrowIfNull(channels);
            if (channels.Length == 0 || channels.Any(string.IsNullOrWhiteSpace) ||
                channels.Distinct(StringComparer.Ordinal).Count() != channels.Length)
            {
                throw new ArgumentException("A nonempty, unique channel order is required.", nameof(channels));
            }
            return Array.AsReadOnly((string[])channels.Clone());
        }

        public int GetBufferSize(int samplesPerChannel)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samplesPerChannel);
            return checked(samplesPerChannel * Channels.Count * BytesPerSample);
        }
    }
}
