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
        private static readonly uint[] Groups = CreateGroups();
        private static readonly Vector128<byte>[] ShuffleMasks = CreateShuffleMasks();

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
                        // With one zero left, the first zero bit gives its position among the remaining levels.
                        int unchanged = Math.Min(remaining - 1, BitOperations.LeadingZeroCount(~window));
                        int gap = remaining - 1 - unchanged;
                        occupied |= ((1u << (remaining + 1)) - 1) ^ (1u << gap);
                        int consumed = Math.Min(unchanged + 1, remaining - 1);
                        bits.ConsumeVlcPrefix(buffered - available + consumed);
                        WriteCoefficients(levels, output, occupied);
                        return;
                    }
                    int start = (zeros << LookupBits) + (int)(window >> (64 - LookupBits));
                    // The final level's run is implicit across all remaining zeros.
                    uint packed = Groups[(start << GroupCountBits) + Math.Min(remaining - 2, MaximumGroupCount - 1)];
                    if (packed == 0)
                    {
                        break;
                    }
                    int length = (int)((packed >> 4) & 15);
                    int count = (int)(packed & 15);
                    occupied |= (packed >> 16) >> (Coefficients - position);
                    position -= ((int)(packed >> 12) & 15) + 1;
                    zeros = (int)(packed >> 8) & 15;
                    remaining -= count;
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

        private static Vector128<byte>[] CreateShuffleMasks()
        {
            Vector128<byte>[] masks = new Vector128<byte>[16];
            Span<byte> indices = stackalloc byte[16];
            for (int mask = 0; mask < masks.Length; mask++)
            {
                int index = 0;
                indices.Fill(0x80);
                for (int lane = 0; lane < 4; lane++)
                {
                    if ((mask & (1 << lane)) == 0)
                    {
                        continue;
                    }
                    for (int value = 0; value < 4; value++)
                    {
                        indices[(lane << 2) + value] = (byte)index++;
                    }
                }
                masks[mask] = Vector128.Create(indices);
            }
            return masks;
        }
    }
}
