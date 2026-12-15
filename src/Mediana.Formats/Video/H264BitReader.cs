// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Formats.Video
{
    /// <summary>Reads an H.264 EBSP payload with checked emulation prevention, alignment and RBSP endings.</summary>
    public ref struct H264BitReader(ReadOnlySpan<byte> payload)
    {
        // A direct block consumes at most 195 bits, plus the starting bit offset and an eight-byte lookahead.
        private const int CavlcWindowBytes = 40;
        private const int CavlcScanBytes = 4096;
        private readonly ReadOnlySpan<byte> data = payload;
        private int offset;
        private int available;
        private ulong buffer;
        private int zeros;
        private int preventionBytes;
        private int cavlcVerifiedEnd;
        private int cavlcEarliestWindowStart;
        private int lastPreventionOffset = -1;

        internal H264BitReader(ReadOnlySpan<byte> payload, scoped in H264BitReaderCheckpoint checkpoint)
            : this(payload)
        {
            offset = checkpoint.Offset;
            available = checkpoint.BufferedBits;
            buffer = checkpoint.Buffer;
            zeros = checkpoint.ZeroBytes;
            preventionBytes = checkpoint.PreventionBytes;
            if (preventionBytes != 0)
            {
                lastPreventionOffset = offset - 1;
            }
        }

        internal H264BitReaderCheckpoint CreateCheckpoint() => new(offset, available, buffer, zeros, preventionBytes);

        public bool ByteAligned => (available & 7) == 0;
        public int BitPosition => checked((int)(((long)offset - preventionBytes) * 8 - available));
        internal long MaximumRemainingBits => (long)(data.Length - offset) * 8 + available;
        internal bool NeedsMoreInput { get; private set; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint ReadBits(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 32);
            if (count > available)
            {
                Fill(count);
            }
            available -= count;
            return (uint)((buffer >> available) & ((1UL << count) - 1));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ReadBit()
        {
            if (available == 0)
            {
                Fill(1);
            }
            return (int)(buffer >> --available) & 1;
        }

        internal ulong ReadCabacLookahead(int required, int maximum, out int count)
        {
            if (required > available)
            {
                Fill(required);
            }
            count = Math.Min(maximum, available);
            available -= count;
            return (buffer >> available) & ((1UL << count) - 1);
        }

        internal void ReturnCabacLookahead(int count) => available += count;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int PeekVlcPrefix(int width, out int bufferedBits)
            => (int)(PeekBitWindow(width, out bufferedBits) >> (64 - width));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ulong PeekBitWindow(int minimum, out int bufferedBits)
        {
            if (available < minimum)
            {
                TryFillWord();
            }
            bufferedBits = available;
            return bufferedBits == 0 ? 0 : buffer << (64 - available);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ConsumeVlcPrefix(int length) => available -= length;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TryOpenCavlcWindow(out ReadOnlySpan<byte> window, out int start, out int prefix)
        {
            start = offset - ((available + 7) >> 3);
            prefix = -available & 7;
            if (start < cavlcEarliestWindowStart || start <= lastPreventionOffset || start > data.Length - CavlcWindowBytes ||
                (start + CavlcWindowBytes > cavlcVerifiedEnd && !ScanCavlcWindow(start)))
            {
                window = default;
                return false;
            }
            window = data.Slice(start, CavlcWindowBytes);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool ScanCavlcWindow(int start)
        {
            int first = Math.Max(0, start - 2);
            int end = start + Math.Min(CavlcScanBytes, data.Length - start);
            ReadOnlySpan<byte> pair = [0, 0];
            int found = data[first..end].IndexOf(pair);
            cavlcVerifiedEnd = found < 0 ? end : first + found;
            if (start + CavlcWindowBytes <= cavlcVerifiedEnd)
            {
                return true;
            }
            cavlcEarliestWindowStart = cavlcVerifiedEnd + Math.Min(3, data.Length - cavlcVerifiedEnd);
            return false;
        }

        internal void DeferCavlcWindow(int start) => cavlcEarliestWindowStart = start + sizeof(ulong);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void CommitCavlcWindow(int end, ulong remaining, int bits)
        {
            offset = end;
            available = bits;
            buffer = remaining >> (64 - bits);
            zeros = data[end - 1] == 0 ? 1 : 0;
        }

        private void Fill(int count)
        {
            do
            {
                if (TryFillWord())
                {
                    return;
                }
                buffer = (buffer << 8) | (uint)ReadByte();
                available += 8;
            }
            while (available < count);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryFillWord()
        {
            int remaining = data.Length - offset;
            if (remaining < sizeof(uint) || zeros >= 2)
            {
                return false;
            }
            if (available <= 7 && remaining >= sizeof(ulong))
            {
                ulong wide = BinaryPrimitives.ReadUInt64BigEndian(data[offset..]);
                // A zero pair inside the word or across its start needs byte-wise emulation-prevention checks.
                ulong zeroBytes = unchecked(wide - 0x0101010101010101UL) & ~wide & 0x8080808080808080UL;
                if ((zeroBytes & (zeroBytes << 8)) == 0 && (zeros == 0 || (wide >> 56) != 0))
                {
                    buffer = (buffer << 56) | (wide >> 8);
                    available += 56;
                    offset += 7;
                    zeros = (wide & 0xff00) == 0 ? 1 : 0;
                    return true;
                }
            }
            uint word = BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
            uint wordZeros = unchecked(word - 0x01010101u) & ~word & 0x80808080u;
            if ((wordZeros & (wordZeros << 8)) != 0 || (zeros != 0 && (word >> 24) == 0))
            {
                return false;
            }
            buffer = (buffer << 32) | word;
            available += 32;
            offset += sizeof(uint);
            zeros = (word & 0xff) == 0 ? 1 : 0;
            return true;
        }

        public bool ReadFlag() => ReadBit() != 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ReadUe(int maximum = int.MaxValue) => ReadUe(maximum, null);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int ReadUe(int maximum, string? field)
        {
            if (available != 0)
            {
                int leading = BitOperations.LeadingZeroCount(buffer << (64 - available));
                int remaining = available - (2 * leading + 1);
                if (remaining >= 0 && leading < 31)
                {
                    available = remaining;
                    int value = (int)((buffer >> remaining) & ((1u << (leading + 1)) - 1)) - 1;
                    if (value > maximum) { ThrowOutOfRange((uint)value, maximum, field); }
                    return value;
                }
            }
            return ReadUnbufferedUe(maximum, field);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ReadUnbufferedUe(int maximum, string? field)
        {
            int leading = ReadZeroPrefix(31, "An H.264 Exp-Golomb value exceeds the supported range.");
            uint value = ((1u << leading) - 1) + ReadBits(leading);
            if (value > maximum) { ThrowOutOfRange(value, maximum, field); }
            return (int)value;
        }

        private static void ThrowOutOfRange(uint value, int maximum, string? field) =>
            throw new InvalidDataException(field is null
                ? "An H.264 syntax value exceeds its permitted range."
                : $"H.264 {field} value {value} exceeds the permitted range 0..{maximum}.");

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int ReadZeroPrefix(int maximum, string diagnostic)
        {
            if (available != 0)
            {
                int leading = BitOperations.LeadingZeroCount(buffer << (64 - available));
                if (leading < available && leading <= maximum)
                {
                    available -= leading + 1;
                    return leading;
                }
            }
            return ReadLongZeroPrefix(maximum, diagnostic);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ReadLongZeroPrefix(int maximum, string diagnostic)
        {
            int leading = 0;
            while (ReadBit() == 0)
            {
                if (++leading > maximum)
                {
                    throw new InvalidDataException(diagnostic);
                }
            }
            return leading;
        }

        public int ReadSe(int minimum = int.MinValue + 1, int maximum = int.MaxValue)
        {
            int code = ReadUe();
            int value = (code & 1) == 0 ? -(code / 2) : code / 2 + 1;
            if (value < minimum || value > maximum)
            {
                throw new InvalidDataException("An H.264 signed syntax value exceeds its permitted range.");
            }
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoreRbspData() => MoreRbspData(allowZeroPadding: false);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool MoreRbspData(bool allowZeroPadding)
        {
            if (available != 0 && (buffer << (64 - available)) != 1UL << 63)
            {
                return true;
            }
            return offset < data.Length && ReadMoreRbspData(allowZeroPadding);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool ReadMoreRbspData(bool allowZeroPadding)
        {
            H264BitReader remaining = this;
            if (available == 0 && remaining.ReadBit() == 0)
            {
                return true;
            }
            if (available != 0)
            {
                remaining.available = 0;
            }
            if (allowZeroPadding && (remaining.available == 0 || (remaining.buffer << (64 - remaining.available)) == 0) &&
                !remaining.data[remaining.offset..].ContainsAnyExcept((byte)0))
            {
                return false;
            }
            while (remaining.available != 0 || remaining.offset < remaining.data.Length)
            {
                if (remaining.ReadBit() != 0)
                {
                    return true;
                }
            }
            return false;
        }

        public void ReadTrailingBits() => _ = ReadTrailingBits(allowZeroPadding: false);

        internal bool ReadTrailingBits(bool allowZeroPadding)
        {
            if (ReadBit() != 1)
            {
                throw new InvalidDataException("The H.264 RBSP stop bit is missing.");
            }
            AlignZero();
            if (available == 0 && offset == data.Length)
            {
                return false;
            }
            if (!allowZeroPadding || (available != 0 && (buffer << (64 - available)) != 0) ||
                data[offset..].ContainsAnyExcept((byte)0))
            {
                throw new InvalidDataException("Unexpected bytes follow the H.264 RBSP trailing bits.");
            }
            available = 0;
            offset = data.Length;
            return true;
        }

        public void AlignOne()
        {
            while (!ByteAligned)
            {
                if (ReadBit() != 1)
                {
                    throw new InvalidDataException("An H.264 CABAC alignment bit is zero.");
                }
            }
        }

        /// <summary>Discards unused bits in the arithmetic terminal byte and validates following zero words.</summary>
        public void ReadCabacPadding() => _ = ReadCabacPadding(allowExtraTrailingData: false);

        internal bool ReadCabacPadding(bool allowExtraTrailingData)
        {
            available -= available & 7;
            bool oddBytes = false;
            bool nonzeroBytes = false;
            while (available != 0 || offset < data.Length)
            {
                if (available == 0 && zeros == 2 && offset == data.Length - 1 && data[offset] == 3)
                {
                    offset++;
                    preventionBytes++;
                    break;
                }
                if (ReadBits(8) != 0)
                {
                    if (!allowExtraTrailingData)
                    {
                        throw new InvalidDataException("The H.264 CABAC zero word is nonzero.");
                    }
                    nonzeroBytes = true;
                }
                oddBytes = !oddBytes;
            }
            if (oddBytes && !allowExtraTrailingData)
            {
                throw new InvalidDataException("The H.264 CABAC zero word is truncated.");
            }
            return oddBytes || nonzeroBytes;
        }

        public void AlignZero()
        {
            while (!ByteAligned)
            {
                if (ReadBit() != 0)
                {
                    throw new InvalidDataException("An H.264 alignment bit is nonzero.");
                }
            }
        }

        private int ReadByte()
        {
            if (offset == data.Length)
            {
                available = 0;
                NeedsMoreInput = true;
                throw new InvalidDataException("The H.264 bitstream is truncated.");
            }
            int value = data[offset++];
            if (zeros == 2)
            {
                if (value == 3)
                {
                    if (offset == data.Length || data[offset] > 3)
                    {
                        available = 0;
                        NeedsMoreInput = offset == data.Length;
                        throw new InvalidDataException($"Invalid H.264 emulation prevention byte at EBSP offset {offset - 1}.");
                    }
                    value = data[offset++];
                    preventionBytes++;
                    lastPreventionOffset = offset - 2;
                    zeros = 0;
                }
                else if (value < 3)
                {
                    available = 0;
                    NeedsMoreInput = value == 0 && offset == data.Length;
                    throw new InvalidDataException($"Missing H.264 emulation prevention byte at EBSP offset {offset - 1}.");
                }
            }
            zeros = value == 0 ? zeros + 1 : 0;
            return value;
        }
    }
}
