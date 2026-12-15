// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Audio
{
    internal static class VorbisSetupReader
    {
        public static bool[] Read(ref VorbisBitReader reader, int channels, CancellationToken token, VorbisSetupVisitor? visitor = null)
        {
            int books = (int)reader.Read(8) + 1;
            for (int book = 0; book < books; book++)
            {
                token.ThrowIfCancellationRequested();
                ReadBook(ref reader, token, visitor);
            }
            int times = (int)reader.Read(6) + 1;
            for (int index = 0; index < times; index++)
            {
                if (reader.Read(16) != 0) { throw new InvalidDataException("A Vorbis time transform is reserved."); }
            }
            int floors = (int)reader.Read(6) + 1;
            for (int index = 0; index < floors; index++) { VorbisSetupSections.ReadFloor(ref reader, books, visitor); }
            int residues = (int)reader.Read(6) + 1;
            for (int index = 0; index < residues; index++) { VorbisSetupSections.ReadResidue(ref reader, books, visitor); }
            int mappings = (int)reader.Read(6) + 1;
            for (int index = 0; index < mappings; index++) { VorbisSetupSections.ReadMapping(ref reader, channels, floors, residues, visitor); }
            int count = (int)reader.Read(6) + 1;
            bool[] modes = new bool[count];
            for (int index = 0; index < count; index++)
            {
                modes[index] = reader.Read(1) != 0;
                uint window = reader.Read(16), transform = reader.Read(16), mapping = reader.Read(8);
                if (window != 0 || transform != 0 || mapping >= mappings)
                {
                    throw new InvalidDataException("A Vorbis mode uses a reserved window/transform or absent mapping.");
                }
                visitor?.Mode(modes[index], (int)mapping);
            }
            if (reader.Read(1) != 1) { throw new InvalidDataException("The Vorbis setup framing bit is absent."); }
            token.ThrowIfCancellationRequested();
            return modes;
        }

        private static void ReadBook(ref VorbisBitReader reader, CancellationToken token, VorbisSetupVisitor? visitor)
        {
            if (reader.Read(24) != 0x564342) { throw new InvalidDataException("The Vorbis codebook sync pattern is invalid."); }
            int dimensions = (int)reader.Read(16);
            uint entries = reader.Read(24);
            if (dimensions == 0 || entries == 0) { throw new InvalidDataException("A Vorbis codebook has zero dimensions or entries."); }
            Span<byte> captured = visitor is null ? [] : visitor.BeginCodebook(dimensions, (int)entries);
            if (visitor is not null && captured.Length != entries) { throw new InvalidOperationException("The Vorbis codebook length storage differs from its declaration."); }
            // A codeword of length L occupies 2^(32-L) leaves. The entry count is at most 24 bits.
            ulong leaves = 0;
            if (reader.Read(1) != 0)
            {
                int length = (int)reader.Read(5) + 1;
                uint consumed = 0;
                while (consumed < entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (length > 32) { throw new InvalidDataException("A Vorbis codeword exceeds 32 bits."); }
                    uint run = reader.Read(VorbisBitReader.ILog(entries - consumed));
                    if (run > entries - consumed) { throw new InvalidDataException("A Vorbis codeword run exceeds its codebook."); }
                    leaves += (ulong)run << (32 - length);
                    if (visitor is not null) { captured.Slice((int)consumed, (int)run).Fill((byte)length); }
                    length++;
                    consumed += run;
                }
            }
            else
            {
                bool sparse = reader.Read(1) != 0;
                leaves = ReadUnorderedLengths(ref reader, (int)entries, sparse, captured, token);
            }
            if (leaves > (1UL << 32))
            {
                throw new InvalidDataException("A Vorbis codebook is oversubscribed.");
            }
            uint lookup = reader.Read(4);
            if (lookup == 0) { visitor?.EndCodebook(token); return; }
            if (lookup > 2) { throw new InvalidDataException("A Vorbis codebook lookup type is reserved."); }
            uint minimum = reader.Read(32), delta = reader.Read(32);
            int valueBits = (int)reader.Read(4) + 1;
            bool sequence = reader.Read(1) != 0;
            long values = lookup switch
            {
                1 => LookupValues(entries, dimensions),
                2 => (long)entries * dimensions,
                _ => throw new InvalidOperationException()
            };
            if (visitor is null) { reader.Skip(values * valueBits); }
            else
            {
                if (values > reader.Remaining / valueBits) { throw new InvalidDataException("The Vorbis codebook lookup is truncated."); }
                Span<ushort> lookupValues = visitor.BeginLookup((int)lookup, minimum, delta, sequence, checked((int)values));
                if (lookupValues.Length != values) { throw new InvalidOperationException("The Vorbis codebook lookup storage differs from its declaration."); }
                for (int index = 0; index < lookupValues.Length; index++)
                {
                    if ((index & 4095) == 0) { token.ThrowIfCancellationRequested(); }
                    lookupValues[index] = (ushort)reader.Read(valueBits);
                }
                visitor.EndCodebook(token);
            }
        }

        private static ulong ReadUnorderedLengths(ref VorbisBitReader reader, int entries, bool sparse,
            scoped Span<byte> captured, CancellationToken token)
        {
            const int bitsPerLength = 5;
            const int mask = (1 << bitsPerLength) - 1;
            int entry = 0;
            ulong leaves = 0;
            if (!sparse && captured.IsEmpty)
            {
                const int batch = 32 / bitsPerLength;
                while (entries - entry >= batch)
                {
                    token.ThrowIfCancellationRequested();
                    uint group = reader.Read(batch * bitsPerLength);
                    leaves += CodewordLeaves(group) + CodewordLeaves(group >> 5) + CodewordLeaves(group >> 10)
                        + CodewordLeaves(group >> 15) + CodewordLeaves(group >> 20) + CodewordLeaves(group >> 25);
                    entry += batch;
                }
            }
            while (entry < entries)
            {
                token.ThrowIfCancellationRequested();
                int available = (int)Math.Min(32, reader.Remaining);
                if (available == 0)
                {
                    throw new InvalidDataException("The Vorbis codebook lengths are truncated.");
                }
                reader.TryPeek(available, out uint bits);
                const uint fivePresent = 1 | 1 << 6 | 1 << 12 | 1 << 18 | 1 << 24;
                if (sparse && captured.IsEmpty && (bits & fivePresent) == fivePresent && available >= 30 && entries - entry >= 5)
                {
                    leaves += CodewordLeaves(bits >> 1) + CodewordLeaves(bits >> 7) + CodewordLeaves(bits >> 13)
                        + CodewordLeaves(bits >> 19) + CodewordLeaves(bits >> 25);
                    reader.Skip(30);
                    entry += 5;
                    continue;
                }
                int consumed = 0;
                do
                {
                    if (sparse)
                    {
                        int absent = Math.Min(entries - entry, Math.Min(available - consumed,
                            System.Numerics.BitOperations.TrailingZeroCount(bits)));
                        entry += absent;
                        consumed += absent;
                        if (entry == entries || available - consumed <= bitsPerLength)
                        {
                            break;
                        }
                        bits >>= absent + 1;
                        consumed++;
                    }
                    leaves += CodewordLeaves(bits);
                    if (!captured.IsEmpty)
                    {
                        captured[entry] = (byte)((bits & mask) + 1);
                    }
                    entry++;
                    bits >>= bitsPerLength;
                    consumed += bitsPerLength;
                }
                while (entry < entries && available - consumed >= bitsPerLength);
                if (consumed == 0 || consumed > available)
                {
                    throw new InvalidDataException("The Vorbis codebook lengths are truncated.");
                }
                reader.Skip(consumed);
            }
            return leaves;
        }

        private static ulong CodewordLeaves(uint packed) => 0x80000000u >> (int)(packed & 31);

        private static uint LookupValues(uint entries, int dimensions)
        {
            if (dimensions == 1) { return entries; }
            uint low = 1, high = entries;
            while (low < high)
            {
                uint candidate = low + (high - low + 1) / 2;
                long power = 1;
                for (int dimension = 0; dimension < dimensions && power <= entries; dimension++) { power *= candidate; }
                if (power <= entries) { low = candidate; }
                else { high = candidate - 1; }
            }
            return low;
        }
    }
}
