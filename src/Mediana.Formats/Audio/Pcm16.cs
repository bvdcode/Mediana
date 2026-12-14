// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Mediana.Formats.Audio
{
    /// <summary>Converts signed 16-bit samples between native storage and an explicit byte order.
    /// The destination may be larger than the input. Only complete input samples are accepted.</summary>
    public static class Pcm16
    {
        public static void ReadBigEndian(ReadOnlySpan<byte> source, Span<short> destination) =>
            Copy(Samples(source), destination, BitConverter.IsLittleEndian);

        public static void ReadLittleEndian(ReadOnlySpan<byte> source, Span<short> destination) =>
            Copy(Samples(source), destination, !BitConverter.IsLittleEndian);

        public static void WriteBigEndian(ReadOnlySpan<short> source, Span<byte> destination) =>
            Copy(source, MemoryMarshal.Cast<byte, short>(destination), BitConverter.IsLittleEndian);

        public static void WriteLittleEndian(ReadOnlySpan<short> source, Span<byte> destination) =>
            Copy(source, MemoryMarshal.Cast<byte, short>(destination), !BitConverter.IsLittleEndian);

        private static ReadOnlySpan<short> Samples(ReadOnlySpan<byte> source)
        {
            if (source.Length % sizeof(short) != 0)
            {
                throw new InvalidDataException("PCM16 input ends in an incomplete sample.");
            }
            return MemoryMarshal.Cast<byte, short>(source);
        }

        private static void Copy(ReadOnlySpan<short> source, Span<short> destination, bool swap)
        {
            if (swap)
            {
                BinaryPrimitives.ReverseEndianness(source, destination);
            }
            else
            {
                source.CopyTo(destination);
            }
        }
    }
}
