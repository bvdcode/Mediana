// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        internal void SetIntra16Modes(int x, int y)
        {
            int start = BlockIndex(0, x, y);
            int stride = Width / 4;
            Span<byte> modes = Modes;
            for (int row = 0; row < 4; row++)
            {
                modes.Slice(start + row * stride, 4).Fill(128 | 2);
            }
        }

        internal void SetIntraModes(int x, int y, ReadOnlySpan<H264IntraModeCode> syntax, bool constrained)
        {
            bool large = syntax.Length == 4;
            bool adaptive = Layout.MacroblockAdaptiveFrameField;
            bool left = !adaptive && IsInCurrentSlice(x - 1, y);
            bool top = !adaptive && IsInCurrentSlice(x, y - 1);
            int start = BlockIndex(0, x, y);
            int stride = Width / 4;
            int above = adaptive ? ExternalBlockIndex(0, x, y, 0, -1) : -1;
            Span<byte> modes = Modes;
            for (int index = 0; index < syntax.Length; index++)
            {
                (int dx, int dy) = large ? ((index & 1) * 8, (index >> 1) * 8) : LumaBlockPosition(index);
                int block = start + (dy >> 2) * stride + (dx >> 2);
                int predicted = 2;
                if (adaptive && (dx == 0 || dy == 0))
                {
                    int leftIndex = dx == 0 ? ExternalBlockIndex(0, x, y + dy, -1, 0) : block - 1;
                    if (leftIndex >= 0 && (dy != 0 || above >= 0))
                    {
                        int topIndex = dy == 0 ? above + dx / 4 : block - stride;
                        predicted = PredictedModeFromBlocks(modes, leftIndex, topIndex, constrained);
                    }
                }
                else if ((left || dx != 0) && (top || dy != 0))
                {
                    predicted = PredictedModeFromBlocks(modes, block - 1, block - stride, constrained);
                }
                byte pending = (byte)(syntax[index].Resolve(predicted) | 128);
                modes[block] = pending;
                if (large)
                {
                    modes[block + 1] = pending;
                    modes[block + stride] = pending;
                    modes[block + stride + 1] = pending;
                }
            }
        }
    }
}
