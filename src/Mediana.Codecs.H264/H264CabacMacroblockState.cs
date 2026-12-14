// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    internal class H264CabacMacroblockState : IDisposable
    {
        public const byte Inter = 26;
        public const byte Skipped = 27;
        public const byte Direct = 28;
        private const int UnavailablePattern = 15;
        private const int PcmPattern = 47;
        private readonly WritableMediaBuffer? owner;
        private Memory<byte> storage;
        private readonly int count;
        private readonly int columns;
        private readonly int firstMacroblock;
        private readonly H264Picture picture;
        private int mappedAddress = -1;
        private int mappedLeft;
        private int mappedTop;
        internal H264CabacBlockFlagWindow? BlockFlags { get; }

        public H264CabacMacroblockState(H264Picture picture, MediaBufferAllocator allocator, int firstMacroblock = 0,
            Memory<byte> shared = default)
        {
            this.picture = picture;
            this.firstMacroblock = firstMacroblock;
            columns = picture.Sequence.WidthInMbs;
            count = picture.Layout.MacroblockCount;
            if (picture.HasPackedResiduals)
            {
                BlockFlags = new(picture.PackedResidualStorage, picture.Sequence.ChromaArrayType == 2);
            }
            if (shared.IsEmpty)
            {
                owner = Allocate(picture, allocator);
                storage = owner.Memory;
            }
            else
            {
                storage = shared;
            }
        }

        internal static WritableMediaBuffer Allocate(H264Picture picture, MediaBufferAllocator allocator) =>
            allocator.Allocate(checked(picture.Layout.MacroblockCount * 4));

        public Span<byte> Types => storage.Span[..count];
        public Span<byte> Patterns => storage.Span.Slice(count, count);
        public Span<byte> ChromaModes => storage.Span.Slice(count * 2, count);
        public Span<byte> DcFlags => storage.Span.Slice(count * 3, count);

        public int Left(int address)
        {
            if (!picture.Layout.MacroblockAdaptiveFrameField)
            {
                return address % columns == 0 || address - 1 < firstMacroblock ? -1 : address - 1;
            }
            EnsureMapped(address);
            return mappedLeft;
        }

        public int Top(int address)
        {
            if (!picture.Layout.MacroblockAdaptiveFrameField)
            {
                return address - columns < firstMacroblock ? -1 : address - columns;
            }
            EnsureMapped(address);
            return mappedTop;
        }

        private void EnsureMapped(int address)
        {
            if (mappedAddress == address && address >= 0)
            {
                return;
            }
            // Only a decoded pair mode is stable. SkipContext can also query a provisional mode.
            bool field = picture.Grid.IsField(address);
            int left = picture.Grid.Neighbour(address, -1, 0, 16, 16, firstMacroblock, field)?.Address ?? -1;
            mappedTop = picture.Grid.Neighbour(address, 0, -1, 16, 16, firstMacroblock, field)?.Address ?? -1;
            mappedLeft = left;
            mappedAddress = address;
        }

        public int FieldPairContext(int address)
        {
            int left = address / 2 % columns == 0 ? -1 : address - 2;
            int top = address - columns * 2;
            return 70 + (left >= firstMacroblock && picture.Grid.IsField(left) ? 1 : 0) +
                (top >= firstMacroblock && picture.Grid.IsField(top) ? 1 : 0);
        }

        public int TypeCondition(int neighbour) => neighbour >= 0 && Types[neighbour] != 0 ? 1 : 0;
        public int SkipCondition(int neighbour) => neighbour >= 0 && Types[neighbour] != Skipped ? 1 : 0;

        public int SkipContext(int address, bool? currentPairField = null)
        {
            if (currentPairField is null)
            {
                return SkipCondition(Left(address)) + SkipCondition(Top(address));
            }
            int left = picture.Grid.Neighbour(address, -1, 0, 16, 16, firstMacroblock, currentPairField)?.Address ?? -1;
            int top = picture.Grid.Neighbour(address, 0, -1, 16, 16, firstMacroblock, currentPairField)?.Address ?? -1;
            return SkipCondition(left) + SkipCondition(top);
        }

        public int BidirectionalTypeCondition(int neighbour) => neighbour >= 0 && Types[neighbour] is not (Skipped or Direct) ? 1 : 0;
        public bool IsIntra(int address) => Types[address] <= 25;

        public int ChromaModeCondition(int neighbour) =>
            neighbour >= 0 && Types[neighbour] != 25 && ChromaModes[neighbour] != 0 ? 1 : 0;

        public (int Left, int Top) PatternNeighbours(int address)
        {
            Span<byte> bytes = storage.Span;
            int left = Left(address);
            int side = PatternNeighbour(bytes, left);
            if (picture.Layout.MacroblockAdaptiveFrameField && left >= 0 &&
                picture.Grid.IsField(address) != picture.Grid.IsField(left))
            {
                side = MixedLeftPattern(bytes, address, side);
            }
            return (side, PatternNeighbour(bytes, Top(address)));
        }

        private int PatternNeighbour(ReadOnlySpan<byte> bytes, int neighbour)
        {
            if (neighbour < 0)
            {
                return UnavailablePattern;
            }
            return bytes[neighbour] == 25 ? PcmPattern : bytes[count + neighbour];
        }

        private int MixedLeftPattern(ReadOnlySpan<byte> bytes, int address, int pattern)
        {
            // Normalize the two touching 8x8 blocks to bits 1 and 3. Chroma uses the upper neighbour.
            const int upperRight = 1 << 1;
            const int lowerRight = 1 << 3;
            if (picture.Grid.IsField(address))
            {
                int bottom = picture.Grid.Neighbour(address, -1, 8, 16, 16, firstMacroblock)?.Address ?? -1;
                return (pattern & ~lowerRight) | ((PatternNeighbour(bytes, bottom) & upperRight) << 2);
            }
            int bit = (address & 1) == 0 ? upperRight : lowerRight;
            return (pattern & bit) == 0 ? pattern & ~(upperRight | lowerRight) : pattern | upperRight | lowerRight;
        }

        public int DcCondition(int neighbour, int plane, bool currentIsIntra)
        {
            if (neighbour < 0)
            {
                return currentIsIntra ? 1 : 0;
            }
            return Types[neighbour] == 25 || (DcFlags[neighbour] & (1 << plane)) != 0 ? 1 : 0;
        }

        public void Dispose()
        {
            storage = default;
            owner?.Dispose();
        }
    }
}
