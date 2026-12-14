// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>


namespace Mediana.Cli
{
    internal record AudioConversionOptions(AudioCodecMode? Codec, int? BitRate, int? Channels)
    {
        public bool IsSpecified => Codec is not null || BitRate is not null || Channels is not null;
        public AudioConversionRequest Create(string extension)
        {
            AudioCodecMode selected = Codec ?? extension switch
            {
                ".mp3" => AudioCodecMode.Mp3,
                ".bit" => AudioCodecMode.G729,
                _ => throw new NotSupportedException("Select AAC for .ts, MP3 for .mp3, or G.729 for .bit output.")
            };
            bool valid = selected switch
            {
                AudioCodecMode.Aac => extension == ".ts",
                AudioCodecMode.Mp3 => extension == ".mp3",
                AudioCodecMode.G729 => extension == ".bit",
                _ => throw new ArgumentOutOfRangeException(nameof(Codec))
            };
            if (!valid) { throw new NotSupportedException("The selected audio codec does not match the output container."); }
            if (Channels is not null && Channels is not (1 or 2))
            {
                throw new ArgumentOutOfRangeException(nameof(Channels), "Select one or two output audio channels.");
            }
            if (selected == AudioCodecMode.G729)
            {
                if (BitRate is not (null or 8000) || Channels is not (null or 1))
                {
                    throw new ArgumentException("G.729 output uses 8000 bits per second and one channel.");
                }
                return new(selected, 8000, 1);
            }
            return new(selected, BitRate ?? 128000, Channels);
        }
    }
}
