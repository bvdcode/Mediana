// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Entropy;
using Mediana.Codecs.Transforms;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Mp2
{
    internal static class Mp2FrameDecoder
    {
        private const int Bands = MpegAudioSynthesis.Subbands;
        private const int Parts = 3;
        private const int SlotsPerPart = 12;
        private const int Slots = Parts * SlotsPerPart;
        private static readonly double[] ScaleFactors = CreateScaleFactors();
        private static ReadOnlySpan<ushort> Levels =>
            [0, 3, 5, 7, 9, 15, 31, 63, 127, 255, 511, 1023, 2047, 4095, 8191, 16383, 32767, 65535];
        private static ReadOnlySpan<sbyte> SampleWidths => [0, -5, -7, 3, -10, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

        public static void Decode(ReadOnlySpan<byte> frame, Mp2FrameHeader header, Span<float> history,
            Span<int> positions, Span<float> output, CancellationToken cancellationToken)
        {
            int channels = header.ChannelCount;
            ReadOnlySpan<byte> rows = Mp2Allocations.GetRows(header);
            int bound = Math.Min(header.JointStereoBound ?? rows.Length, rows.Length);
            int dataStart = Mp2FrameHeader.HeaderBytes + (header.HasCrc ? sizeof(ushort) : 0);
            ReadOnlySpan<byte> payload = frame[dataStart..];
            Mp2BitReader bits = new(payload);
            Span<byte> allocations = stackalloc byte[2 * Bands];
            Span<byte> selection = stackalloc byte[2 * Bands];
            ReadAllocations(ref bits, rows, bound, channels, allocations);
            ReadSelection(ref bits, allocations[..(rows.Length * channels)], selection);
            if (header.HasCrc)
            {
                ushort checksum = MpegAudioCrc.Update(ushort.MaxValue, frame.Slice(2, 2));
                checksum = MpegAudioCrc.UpdateBits(checksum, payload, bits.Position);
                if (checksum != BinaryPrimitives.ReadUInt16BigEndian(frame[Mp2FrameHeader.HeaderBytes..]))
                {
                    throw new InvalidDataException("The MPEG Layer II frame CRC is invalid.");
                }
            }
            Span<double> scales = stackalloc double[2 * Bands * Parts];
            ReadScales(ref bits, allocations[..(rows.Length * channels)], selection, scales);
            Span<double> subbands = stackalloc double[2 * Bands * Slots];
            subbands.Clear();
            for (int slot = 0; slot < Slots; slot += 3)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadGroup(ref bits, allocations, scales, rows.Length, bound, channels, slot, subbands);
            }
            for (int channel = 0; channel < channels; channel++)
            {
                MpegAudioSynthesis.Process(subbands.Slice(channel * Bands * Slots, Bands * Slots),
                    history.Slice(channel * MpegAudioSynthesis.HistoryLength, MpegAudioSynthesis.HistoryLength),
                    ref positions[channel], output, channels, channel);
            }
        }

        private static void ReadAllocations(ref Mp2BitReader bits, ReadOnlySpan<byte> rows, int bound,
            int channels, scoped Span<byte> allocations)
        {
            for (int band = 0; band < rows.Length; band++)
            {
                int row = rows[band];
                int width = Mp2Allocations.CodeBits(row);
                ReadOnlySpan<byte> choices = Mp2Allocations.Quantizers(row);
                int offset = band * channels;
                byte first = choices[bits.Read(width)];
                allocations[offset] = first;
                if (channels == 2)
                {
                    allocations[offset + 1] = band < bound ? choices[bits.Read(width)] : first;
                }
            }
        }

        private static void ReadSelection(ref Mp2BitReader bits, scoped ReadOnlySpan<byte> allocations,
            scoped Span<byte> selection)
        {
            for (int i = 0; i < allocations.Length; i++)
            {
                if (allocations[i] != 0)
                {
                    selection[i] = (byte)bits.Read(2);
                }
            }
        }

        private static void ReadScales(ref Mp2BitReader bits, scoped ReadOnlySpan<byte> allocations,
            scoped ReadOnlySpan<byte> selection, scoped Span<double> scales)
        {
            for (int i = 0; i < allocations.Length; i++)
            {
                int allocation = allocations[i];
                if (allocation == 0)
                {
                    continue;
                }
                int first = bits.Read(6);
                int second = selection[i] == 0 ? bits.Read(6) : first;
                int third = selection[i] == 2 ? first : bits.Read(6);
                double inverseSteps = 2.0 / Levels[allocation];
                scales[i * Parts] = ScaleFactors[first] * inverseSteps;
                scales[i * Parts + 1] = ScaleFactors[selection[i] == 3 ? third : second] * inverseSteps;
                scales[i * Parts + 2] = ScaleFactors[third] * inverseSteps;
            }
        }

        private static void ReadGroup(ref Mp2BitReader bits, scoped ReadOnlySpan<byte> allocations,
            scoped ReadOnlySpan<double> scales, int bands, int bound, int channels, int slot, scoped Span<double> subbands)
        {
            int part = slot / SlotsPerPart;
            for (int band = 0; band < bands; band++)
            {
                int offset = band * channels;
                int position = band * Slots + slot;
                int codedChannels = band < bound ? channels : 1;
                for (int channel = 0; channel < codedChannels; channel++)
                {
                    int allocation = allocations[offset + channel];
                    if (allocation == 0)
                    {
                        continue;
                    }
                    int levels = Levels[allocation];
                    (int a, int b, int c) = ReadSamples(ref bits, levels, SampleWidths[allocation]);
                    int scale = (offset + channel) * Parts + part;
                    WriteSamples(subbands[(channel * Bands * Slots + position)..], a, b, c, levels, scales[scale]);
                    if (band >= bound)
                    {
                        WriteSamples(subbands[(Bands * Slots + position)..], a, b, c, levels, scales[scale + Parts]);
                    }
                }
            }
        }

        private static (int First, int Second, int Third) ReadSamples(ref Mp2BitReader bits, int levels, int width)
        {
            if (width > 0)
            {
                int first = bits.Read(width);
                int second = bits.Read(width);
                int third = bits.Read(width);
                if (first >= levels || second >= levels || third >= levels)
                {
                    throw new InvalidDataException("An MPEG Layer II sample uses a reserved quantizer code.");
                }
                return (first, second, third);
            }
            int packed = bits.Read(-width);
            int a = packed % levels;
            int remaining = packed / levels;
            int c = remaining / levels;
            if (c >= levels)
            {
                throw new InvalidDataException("An MPEG Layer II sample group uses a reserved quantizer code.");
            }
            return (a, remaining % levels, c);
        }

        private static void WriteSamples(Span<double> destination, int a, int b, int c, int levels, double factor)
        {
            int centre = levels >> 1;
            destination[0] = (a - centre) * factor;
            destination[1] = (b - centre) * factor;
            destination[2] = (c - centre) * factor;
        }

        private static double[] CreateScaleFactors()
        {
            double[] scales = new double[64];
            for (int i = 0; i < 63; i++)
            {
                scales[i] = double.Exp2(1 - i / 3.0);
            }
            return scales;
        }
    }
}
