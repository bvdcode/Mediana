// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Aac
{
    internal static class AacChannelParser
    {
        public static void Read(ref AacBitReader bits, AacChannelState channel, int frequencyIndex,
            AacWindowInfo? commonWindow, bool allowIntensity, CancellationToken cancellationToken)
        {
            channel.ClearFrame();
            int gain = bits.Read(8);
            channel.Info = commonWindow ?? AacWindowInfo.Read(ref bits, frequencyIndex);
            AacChannelSyntax syntax = new(channel.Info, channel.Books, channel.Scales, channel.Quantized, channel.TnsFilters);
            channel.HasZeroSpectrum = !ReadCore(ref bits, syntax, gain, allowIntensity, cancellationToken);
        }

        public static void Inspect(ref AacBitReader bits, int frequencyIndex, AacWindowInfo? commonWindow,
            bool allowIntensity, CancellationToken cancellationToken)
        {
            int gain = bits.Read(8);
            AacWindowInfo info = commonWindow ?? AacWindowInfo.Read(ref bits, frequencyIndex);
            Span<byte> books = stackalloc byte[512];
            Span<int> quantized = stackalloc int[1024];
            books.Clear();
            quantized.Clear();
            ReadCore(ref bits, new(info, books, [], quantized, null), gain, allowIntensity, cancellationToken);
        }

        private static bool ReadCore(ref AacBitReader bits, scoped AacChannelSyntax channel, int gain, bool allowIntensity,
            CancellationToken cancellationToken)
        {
            bool coded = ReadSections(ref bits, channel, allowIntensity);
            if (coded)
            {
                ReadScales(ref bits, channel, gain);
            }
            Span<int> pulsePositions = stackalloc int[4];
            Span<int> pulseAmplitudes = stackalloc int[4];
            int pulses = 0;
            if (bits.Read(1) != 0)
            {
                pulses = ReadPulses(ref bits, channel.Info, pulsePositions, pulseAmplitudes);
            }
            if (bits.Read(1) != 0)
            {
                AacTemporalNoiseShaping.Read(ref bits, channel.Info, channel.Filters);
            }
            if (bits.Read(1) != 0)
            {
                throw new InvalidDataException("Gain control data is not permitted in AAC-LC.");
            }
            if (coded)
            {
                ReadSpectrum(ref bits, channel, cancellationToken);
            }
            for (int index = 0; index < pulses; index++)
            {
                ref int value = ref channel.Quantized[pulsePositions[index]];
                value += value > 0 ? pulseAmplitudes[index] : -pulseAmplitudes[index];
                if (Math.Abs(value) > 8191)
                {
                    throw new InvalidDataException("The AAC pulse exceeds the spectral magnitude limit.");
                }
            }
            return coded;
        }

        private static bool ReadSections(ref AacBitReader bits, scoped AacChannelSyntax channel, bool allowIntensity)
        {
            AacWindowInfo info = channel.Info;
            bool coded = false;
            int width = info.ShortWindow ? 3 : 5;
            int escape = (1 << width) - 1;
            for (int group = 0; group < info.Groups.Length; group++)
            {
                int band = 0;
                while (band < info.MaxBands)
                {
                    int codebook = bits.Read(4);
                    if (codebook == 12 || (!allowIntensity && codebook is 14 or 15))
                    {
                        throw new InvalidDataException("The AAC section uses a codebook that is not permitted in this channel.");
                    }
                    int length = 0;
                    int increment;
                    do
                    {
                        increment = bits.Read(width);
                        length += increment;
                        if (length > info.MaxBands - band)
                        {
                            throw new InvalidDataException("The AAC section exceeds the active band count.");
                        }
                    } while (increment == escape);
                    if (length == 0)
                    {
                        throw new InvalidDataException("The AAC section length must be positive.");
                    }
                    channel.Books.Slice(group * 64 + band, length).Fill((byte)codebook);
                    coded |= codebook != 0;
                    band += length;
                }
            }
            return coded;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void ReadScales(ref AacBitReader bits, scoped AacChannelSyntax channel, int gain)
        {
            int scale = gain;
            int intensity = 0;
            int noise = gain - 90 - 256;
            bool firstNoise = true;
            for (int group = 0; group < channel.Info.Groups.Length; group++)
            {
                for (int band = 0; band < channel.Info.MaxBands; band++)
                {
                    int index = group * 64 + band;
                    int value;
                    switch (channel.Books[index])
                    {
                        case 0:
                            continue;
                        case 13:
                            noise += firstNoise ? bits.Read(9) : AacHuffman.ReadScaleFactor(ref bits);
                            firstNoise = false;
                            value = noise;
                            break;
                        case 14:
                        case 15:
                            intensity += AacHuffman.ReadScaleFactor(ref bits);
                            value = intensity;
                            break;
                        case >= 1 and <= 11:
                            scale += AacHuffman.ReadScaleFactor(ref bits);
                            if (scale is < 0 or > 255)
                            {
                                throw new InvalidDataException("The AAC scale factor is outside its permitted range.");
                            }
                            value = scale;
                            break;
                        default:
                            throw new InvalidDataException("The AAC scale factor codebook is invalid.");
                    }
                    if (!channel.Scales.IsEmpty)
                    {
                        channel.Scales[index] = value;
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void ReadSpectrum(ref AacBitReader bits, scoped AacChannelSyntax channel, CancellationToken cancellationToken)
        {
            AacWindowInfo info = channel.Info;
            Span<int> quantized = channel.Quantized;
            ReadOnlySpan<byte> books = channel.Books;
            ReadOnlySpan<int> bands = info.Bands;
            int windowSize = info.WindowSize;
            int offset = 0;
            for (int group = 0; group < info.Groups.Length; group++)
            {
                int windows = info.Groups[group];
                ReadOnlySpan<byte> groupBooks = books.Slice(group * 64, info.MaxBands);
                for (int band = 0; band < groupBooks.Length; band++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int codebook = groupBooks[band];
                    if (codebook is 0 or 13 or 14 or 15)
                    {
                        continue;
                    }
                    int start = offset + bands[band];
                    if (windows == 1)
                    {
                        // Grouped short windows interleave bands. A single window has consecutive tuples.
                        while (band + 1 < groupBooks.Length && groupBooks[band + 1] == codebook)
                        {
                            band++;
                        }
                    }
                    int end = offset + bands[band + 1];
                    for (int window = 0; window < windows; window++)
                    {
                        AacHuffman.ReadSpectrum(ref bits, codebook, quantized[start..end]);
                        start += windowSize;
                        end += windowSize;
                    }
                }
                offset += windows * windowSize;
            }
        }

        private static int ReadPulses(ref AacBitReader bits, AacWindowInfo info,
            scoped Span<int> positions, scoped Span<int> amplitudes)
        {
            if (info.ShortWindow)
            {
                throw new InvalidDataException("AAC pulse data is not permitted in short windows.");
            }
            int count = bits.Read(2) + 1;
            int band = bits.Read(6);
            if (band >= info.Bands.Length - 1)
            {
                throw new InvalidDataException("The AAC pulse start band is invalid.");
            }
            int position = info.Bands[band];
            for (int index = 0; index < count; index++)
            {
                position += bits.Read(5);
                if (position >= 1024)
                {
                    throw new InvalidDataException("The AAC pulse exceeds the spectral buffer.");
                }
                positions[index] = position;
                amplitudes[index] = bits.Read(4);
            }
            return count;
        }
    }
}
