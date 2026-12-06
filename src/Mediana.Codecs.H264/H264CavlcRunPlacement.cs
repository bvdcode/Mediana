// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static class H264CavlcRunPlacement
    {
        private const int LookupBits = 8;
        private const int Coefficients = 16;
        private const int GroupCountBits = 3;
        private const int MaximumGroupCount = 1 << GroupCountBits;
        private const int ShortPrefixBits = 3;
        private const int SmallestLongRunContext = 7;
        private const int HalfBlockMask = (1 << (Coefficients / 2)) - 1;
        private static readonly uint[] Groups = CreateGroups();
        private static readonly Vector128<byte>[] ShuffleMasks = CreateShuffles(Vector128<int>.Count, sizeof(int));
        private static readonly Vector128<byte>[] ShortShuffles = CreateShuffles(Vector128<short>.Count, sizeof(short));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool PlaceDirect(ref H264CavlcDirectWindow window, scoped ReadOnlySpan<short> levels,
            scoped Span<int> output, int remaining, int zeros)
        {
            if (remaining == 1)
            {
                short level = levels[0];
                output.Clear();
                output[zeros] = level;
                return true;
            }
            uint occupied = 0;
            int position = remaining + zeros;
            while (remaining > 1 && zeros != 0)
            {
                if (zeros == 1)
                {
                    window.Ensure(remaining - 1);
                    occupied |= ReadSingleZero(window.Value, remaining, out int consumed);
                    window.Skip(consumed);
                    WriteDirectCoefficients(levels, output, occupied);
                    return true;
                }
                window.Ensure(LookupBits);
                uint packed = LookupGroup(window.Value, remaining, zeros);
                if (packed == 0)
                {
                    return false;
                }
                AddGroup(packed, ref occupied, ref position, ref remaining, ref zeros);
                window.Skip((int)((packed >> 4) & 15));
            }
            occupied |= ((1u << remaining) - 1) << (position - remaining);
            WriteDirectCoefficients(levels, output, occupied);
            return true;
        }

        internal static void Place(ref H264BitReader bits, scoped ReadOnlySpan<int> levels, scoped Span<int> output, int remaining, int zeros)
        {
            Debug.Assert(levels.Length == Coefficients && output.Length is 15 or 16);
            Debug.Assert(remaining > 0 && zeros > 0 && remaining + zeros <= output.Length);
            int position = remaining + zeros;
            uint occupied = 0;
            while (remaining > 1 && zeros != 0)
            {
                ulong window = bits.PeekBitWindow(LookupBits, out int buffered);
                int available = buffered;
                while (available >= LookupBits && remaining > 1 && zeros != 0)
                {
                    if (zeros == 1 && available >= remaining - 1)
                    {
                        occupied |= ReadSingleZero(window, remaining, out int consumed);
                        bits.ConsumeVlcPrefix(buffered - available + consumed);
                        WriteCoefficients(levels, output, occupied);
                        return;
                    }
                    uint packed = LookupGroup(window, remaining, zeros);
                    if (packed == 0)
                    {
                        break;
                    }
                    int length = (int)((packed >> 4) & 15);
                    AddGroup(packed, ref occupied, ref position, ref remaining, ref zeros);
                    window <<= length;
                    available -= length;
                }
                bits.ConsumeVlcPrefix(buffered - available);
                if (remaining == 1 || zeros == 0)
                {
                    break;
                }
                int run = H264CavlcTables.RunBefore[Math.Min(zeros, SmallestLongRunContext) - 1].Read(ref bits);
                if (run > zeros)
                {
                    throw new InvalidDataException("The H.264 coefficient run exceeds the remaining zeros.");
                }
                occupied |= 1u << --position;
                position -= run;
                zeros -= run;
                remaining--;
            }
            occupied |= ((1u << remaining) - 1) << (position - remaining);
            WriteCoefficients(levels, output, occupied);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ReadSingleZero(ulong window, int remaining, out int consumed)
        {
            // With one zero left, the first zero bit gives its position among the remaining levels.
            int unchanged = Math.Min(remaining - 1, BitOperations.LeadingZeroCount(~window));
            int gap = remaining - 1 - unchanged;
            consumed = Math.Min(unchanged + 1, remaining - 1);
            return ((1u << (remaining + 1)) - 1) ^ (1u << gap);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint LookupGroup(ulong window, int remaining, int zeros)
        {
            int start = (zeros << LookupBits) + (int)(window >> (64 - LookupBits));
            // The final level's run is implicit across all remaining zeros.
            return Groups[(start << GroupCountBits) + Math.Min(remaining - 2, MaximumGroupCount - 1)];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void AddGroup(uint packed, ref uint occupied, ref int position, ref int remaining, ref int zeros)
        {
            occupied |= (packed >> 16) >> (Coefficients - position);
            position -= ((int)(packed >> 12) & 15) + 1;
            zeros = (int)(packed >> 8) & 15;
            remaining -= (int)(packed & 15);
        }

        private static uint[] CreateGroups()
        {
            int[][] prefixes = H264CavlcTables.RunBefore.Select(table => table.BuildPrefixTable(ShortPrefixBits)).ToArray();
            uint[] groups = new uint[Coefficients << (LookupBits + GroupCountBits)];
            for (int startZeros = 1; startZeros < Coefficients; startZeros++)
            {
                for (int code = 0; code < 1 << LookupBits; code++)
                {
                    int zeros = startZeros;
                    int consumed = 0;
                    int count = 0;
                    int extent = 0;
                    uint mask = 0;
                    int start = ((startZeros << LookupBits) + code) << GroupCountBits;
                    while (zeros != 0 && consumed < LookupBits && extent < Coefficients)
                    {
                        int index = ((code << consumed) >> (LookupBits - ShortPrefixBits)) & 7;
                        int entry = prefixes[Math.Min(zeros, SmallestLongRunContext) - 1][index];
                        int length = entry & H264Vlc.LengthMask;
                        int run = entry >> H264Vlc.LengthBits;
                        if (entry <= 0 || consumed + length > LookupBits || extent + 1 + run > Coefficients)
                        {
                            break;
                        }
                        mask |= 1u << (Coefficients - 1 - extent);
                        count++;
                        consumed += length;
                        extent += 1 + run;
                        zeros -= run;
                        groups[start + count - 1] = Pack(mask, extent, zeros, consumed, count);
                    }
                    groups.AsSpan(start + count, MaximumGroupCount - count).Fill(Pack(mask, extent, zeros, consumed, count));
                }
            }
            return groups;
        }

        private static uint Pack(uint mask, int extent, int zeros, int consumed, int count) => count == 0
            ? 0 : (mask << 16) | (uint)((extent - 1) << 12 | zeros << 8 | consumed << 4 | count);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteDirectCoefficients(ReadOnlySpan<short> levels, Span<int> output, uint occupied)
        {
            ref short source = ref MemoryMarshal.GetReference(levels);
            ref int destination = ref MemoryMarshal.GetReference(output);
            int end = output.Length - Vector128<short>.Count;
            uint preceding = occupied & ((1u << end) - 1);
            // Load both parts before writing, because the levels occupy the same storage as the output.
            Vector128<short> first = Vector128.LoadUnsafe(ref source);
            Vector128<short> last = Vector128.LoadUnsafe(ref source, (uint)BitOperations.PopCount(preceding));
            first = Ssse3.Shuffle(first.AsByte(), ShortShuffles[occupied & HalfBlockMask]).AsInt16();
            last = Ssse3.Shuffle(last.AsByte(), ShortShuffles[occupied >> end]).AsInt16();
            WriteWidened(first, ref destination, 0);
            WriteWidened(last, ref destination, (nuint)end);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteWidened(Vector128<short> values, ref int destination, nuint offset)
        {
            if (Avx2.IsSupported)
            {
                Avx2.ConvertToVector256Int32(values).StoreUnsafe(ref destination, offset);
                return;
            }
            Vector128.WidenLower(values).StoreUnsafe(ref destination, offset);
            Vector128.WidenUpper(values).StoreUnsafe(ref destination, offset + (nuint)Vector128<int>.Count);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteCoefficients(ReadOnlySpan<int> levels, Span<int> output, uint occupied)
        {
            ref int input = ref MemoryMarshal.GetReference(levels);
            ref int destination = ref MemoryMarshal.GetReference(output);
            Expand(ref input, (int)(occupied & 15), 0).StoreUnsafe(ref destination);
            Expand(ref input, (int)((occupied >> 4) & 15), (uint)BitOperations.PopCount(occupied & 15)).StoreUnsafe(ref destination, 4);
            Expand(ref input, (int)((occupied >> 8) & 15), (uint)BitOperations.PopCount(occupied & 255)).StoreUnsafe(ref destination, 8);
            Vector128<int> last = Expand(ref input, (int)(occupied >> 12), (uint)BitOperations.PopCount(occupied & 4095));
            if (output.Length == Coefficients)
            {
                last.StoreUnsafe(ref destination, 12);
            }
            else
            {
                last.GetLower().StoreUnsafe(ref destination, 12);
                Unsafe.Add(ref destination, 14) = last.GetElement(2);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> Expand(ref int input, int mask, uint offset) =>
            Ssse3.Shuffle(Vector128.LoadUnsafe(ref input, offset).AsByte(), ShuffleMasks[mask]).AsInt32();

        private static Vector128<byte>[] CreateShuffles(int lanes, int bytesPerLane)
        {
            Vector128<byte>[] masks = new Vector128<byte>[1 << lanes];
            Span<byte> indices = stackalloc byte[16];
            for (int mask = 0; mask < masks.Length; mask++)
            {
                int index = 0;
                indices.Fill(0x80);
                for (int lane = 0; lane < lanes; lane++)
                {
                    if ((mask & (1 << lane)) == 0)
                    {
                        continue;
                    }
                    for (int value = 0; value < bytesPerLane; value++)
                    {
                        indices[lane * bytesPerLane + value] = (byte)index++;
                    }
                }
                masks[mask] = Vector128.Create(indices);
            }
            return masks;
        }
    }
}
