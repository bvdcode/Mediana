// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal class H264CabacBlockFlagWindow(Memory<byte> storage, bool chroma422 = false)
    {
        private int address;
        private uint current;
        private uint leftFlags;
        private uint topFlags;

        private Span<uint> Flags => MemoryMarshal.Cast<byte, uint>(storage.Span);

        public void Begin(int macroblock, int left, int top, bool intra, bool mixedLeft = false, bool field = false)
        {
            address = macroblock;
            current = 0;
            ReadOnlySpan<uint> flags = Flags;
            uint unavailable = intra ? uint.MaxValue : 0;
            if (mixedLeft)
            {
                // In a frame pair the left neighbour at y=0 is always the upper macroblock.
                leftFlags = field
                    ? H264CodedBlockFlags.FrameToFieldBorder(flags[left], flags[left + 1], chroma422)
                    : H264CodedBlockFlags.FieldToFrameBorder(flags[left], address & 1, chroma422);
            }
            else
            {
                leftFlags = H264CodedBlockFlags.LeftBorder(left < 0 ? unavailable : flags[left]);
            }
            topFlags = H264CodedBlockFlags.TopBorder(top < 0 ? unavailable : flags[top], chroma422);
        }

        public int Context(int block) => (int)(((leftFlags >> block) & 1u) | (((topFlags >> block) & 1u) << 1));

        public void Mark4x4(int block) => Mark(1u << block);

        public void Mark8x8(int block) => Mark(0x33u << block);

        public void Complete() => Flags[address] = current;

        private void Mark(uint flags)
        {
            current |= flags;
            leftFlags |= H264CodedBlockFlags.InteriorLeft(flags);
            topFlags |= H264CodedBlockFlags.InteriorTop(flags, chroma422);
        }
    }
}
