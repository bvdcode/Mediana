// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal readonly struct RgbBytePacking
    {
        private static readonly Dictionary<VideoPixelFormat, PackedRgbLayout> Layouts = new()
        {
            [VideoPixelFormat.Rgb24] = PackedRgbLayout.Rgb24,
            [VideoPixelFormat.Bgr24] = PackedRgbLayout.Bgr24,
            [VideoPixelFormat.Rgba32] = PackedRgbLayout.Rgba32,
            [VideoPixelFormat.Bgra32] = PackedRgbLayout.Bgra32,
            [VideoPixelFormat.Argb32] = PackedRgbLayout.Argb32,
            [VideoPixelFormat.Abgr32] = PackedRgbLayout.Abgr32,
            [VideoPixelFormat.Rgbx32] = PackedRgbLayout.Rgbx32,
            [VideoPixelFormat.Bgrx32] = PackedRgbLayout.Bgrx32,
            [VideoPixelFormat.Xrgb32] = PackedRgbLayout.Xrgb32,
            [VideoPixelFormat.Xbgr32] = PackedRgbLayout.Xbgr32,
        };

        private readonly int red;
        private readonly int green;
        private readonly int blue;
        private readonly int alpha;
        private readonly Vector128<byte> shuffle;
        private readonly Vector128<byte> keep;
        private readonly Vector128<byte> toRgba;

        private RgbBytePacking(int bytes, int red, int green, int blue, int alpha = -1)
        {
            Bytes = bytes;
            this.red = red;
            this.green = green;
            this.blue = blue;
            this.alpha = alpha;
            Span<byte> order = stackalloc byte[16];
            order.Fill(byte.MaxValue);
            Span<byte> reverse = stackalloc byte[16];
            reverse.Fill(byte.MaxValue);
            for (int pixel = 0; pixel < 4; pixel++)
            {
                int index = pixel * bytes;
                order[index + red] = (byte)(pixel * 4);
                order[index + green] = (byte)(pixel * 4 + 1);
                order[index + blue] = (byte)(pixel * 4 + 2);
                reverse[pixel * 4] = (byte)(index + red);
                reverse[pixel * 4 + 1] = (byte)(index + green);
                reverse[pixel * 4 + 2] = (byte)(index + blue);
                if (alpha >= 0)
                {
                    reverse[pixel * 4 + 3] = (byte)(index + alpha);
                    order[index + alpha] = (byte)(pixel * 4 + 3);
                }
            }
            shuffle = Vector128.Create<byte>(order);
            toRgba = Vector128.Create<byte>(reverse);
            keep = Vector128.Equals(shuffle, Vector128.Create(byte.MaxValue));
        }

        internal int Bytes { get; }
        internal int Alpha => alpha;

        internal static bool TryGetLayout(VideoPixelFormat pixels, out PackedRgbLayout layout) =>
            Layouts.TryGetValue(pixels, out layout);

        internal static bool IsRgb(VideoPixelFormat pixels) =>
            pixels is PlanarVideoPixelFormat { ColorModel: PlanarColorModel.Gbr } || Layouts.ContainsKey(pixels);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Read(ReadOnlySpan<byte> pixel, out byte r, out byte g, out byte b, out byte a)
        {
            r = pixel[red];
            g = pixel[green];
            b = pixel[blue];
            a = alpha < 0 ? byte.MaxValue : pixel[alpha];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<byte> ReadFour(ReadOnlySpan<byte> source)
        {
            Vector128<byte> rgba = Vector128.Shuffle(Vector128.Create(source), toRgba);
            return alpha < 0 ? rgba | Vector128.Equals(toRgba, Vector128.Create(byte.MaxValue)) : rgba;
        }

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
