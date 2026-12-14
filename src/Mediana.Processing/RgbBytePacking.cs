// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Processing
{
    internal readonly struct RgbBytePacking
    {
        private readonly int red;
        private readonly int green;
        private readonly int blue;
        private readonly int alpha;
        private readonly Vector128<byte> shuffle;
        private readonly Vector128<byte> keep;

        private RgbBytePacking(int bytes, int red, int green, int blue, int alpha = -1)
        {
            Bytes = bytes;
            this.red = red;
            this.green = green;
            this.blue = blue;
            this.alpha = alpha;
            Span<byte> order = stackalloc byte[16];
            order.Fill(byte.MaxValue);
            for (int pixel = 0; pixel < 4; pixel++)
            {
                int index = pixel * bytes;
                order[index + red] = (byte)(pixel * 4);
                order[index + green] = (byte)(pixel * 4 + 1);
                order[index + blue] = (byte)(pixel * 4 + 2);
                if (alpha >= 0)
                {
                    order[index + alpha] = (byte)(pixel * 4 + 3);
                }
            }
            shuffle = Vector128.Create<byte>(order);
            keep = Vector128.Equals(shuffle, Vector128.Create(byte.MaxValue));
        }

        internal int Bytes { get; }

        internal static RgbBytePacking Create(PackedRgbLayout layout) => layout switch
        {
            PackedRgbLayout.Rgb24 => new(3, 0, 1, 2),
            PackedRgbLayout.Bgr24 => new(3, 2, 1, 0),
            PackedRgbLayout.Rgba32 => new(4, 0, 1, 2, 3),
            PackedRgbLayout.Bgra32 => new(4, 2, 1, 0, 3),
            PackedRgbLayout.Argb32 => new(4, 1, 2, 3, 0),
            PackedRgbLayout.Abgr32 => new(4, 3, 2, 1, 0),
            PackedRgbLayout.Rgbx32 => new(4, 0, 1, 2),
            PackedRgbLayout.Bgrx32 => new(4, 2, 1, 0),
            PackedRgbLayout.Xrgb32 => new(4, 1, 2, 3),
            PackedRgbLayout.Xbgr32 => new(4, 3, 2, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(layout))
        };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void WriteFour(Span<byte> destination, Vector128<byte> rgba)
        {
            Vector128<byte> pixels = Vector128.Shuffle(rgba, shuffle);
            if (Bytes == 3)
            {
                ulong first = pixels.AsUInt64().GetElement(0);
                uint last = pixels.AsUInt32().GetElement(2);
                MemoryMarshal.Write(destination, in first);
                MemoryMarshal.Write(destination[8..], in last);
                return;
            }
            if (alpha < 0)
            {
                pixels |= Vector128.Create<byte>(destination) & keep;
            }
            pixels.CopyTo(destination);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Write(Span<byte> destination, byte r, byte g, byte b, byte a)
        {
            destination[red] = r;
            destination[green] = g;
            destination[blue] = b;
            if (alpha >= 0)
            {
                destination[alpha] = a;
            }
        }
    }
}
