// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8LoopFilter
    {
        internal static void Apply(Span<byte> pixels, int start, int step, int along, int count, int limit, int inner,
            int hev, bool macroblock, bool simple)
        {
            int filtered = 0;
            if (Vector128.IsHardwareAccelerated && (along == 1 || Sse2.IsSupported))
            {
                int lanes = Vector128<short>.Count;
                for (; filtered <= count - lanes; filtered += lanes)
                {
                    Vp8LoopFilterVector.Apply(pixels, start + filtered * along, step, along, limit, inner, hev, macroblock, simple);
                }
            }
            if (filtered < count)
            {
                ApplyScalar(pixels, start + filtered * along, step, along, count - filtered, limit, inner, hev, macroblock, simple);
            }
        }

        internal static void ApplyScalar(Span<byte> pixels, int start, int step, int along, int count, int limit, int inner,
            int hev, bool macroblock, bool simple)
        {
            for (int index = 0; index < count; index++)
            {
                int at = start + index * along;
                int p0 = pixels[at - step];
                int p1 = pixels[at - 2 * step];
                int q0 = pixels[at];
                int q1 = pixels[at + step];
                if (2 * Math.Abs(p0 - q0) + (Math.Abs(p1 - q1) >> 1) > limit)
                {
                    continue;
                }
                bool high = Math.Abs(p1 - p0) > hev || Math.Abs(q1 - q0) > hev;
                if (!simple &&
                    (Math.Abs(pixels[at - 4 * step] - pixels[at - 3 * step]) > inner || Math.Abs(pixels[at - 3 * step] - p1) > inner ||
                     Math.Abs(p1 - p0) > inner || Math.Abs(pixels[at + 3 * step] - pixels[at + 2 * step]) > inner ||
                     Math.Abs(pixels[at + 2 * step] - q1) > inner || Math.Abs(q1 - q0) > inner))
                {
                    continue;
                }
                bool outer = simple || high;
                int value = Clamp((outer || macroblock ? Clamp(p1 - q1) : 0) + 3 * (q0 - p0));
                if (!simple && macroblock && !high)
                {
                    for (int distance = 0; distance < 3; distance++)
                    {
                        int change = ((27 - distance * 9) * value + 63) >> 7;
                        int left = at - (distance + 1) * step;
                        int right = at + distance * step;
                        pixels[left] = Byte(pixels[left] + change);
                        pixels[right] = Byte(pixels[right] - change);
                    }
                }
                else
                {
                    int first = Clamp(value + 4) >> 3;
                    int second = Clamp(value + 3) >> 3;
                    pixels[at - step] = Byte(p0 + second);
                    pixels[at] = Byte(q0 - first);
                    if (!outer)
                    {
                        int change = (first + 1) >> 1;
                        pixels[at - 2 * step] = Byte(p1 + change);
                        pixels[at + step] = Byte(q1 - change);
                    }
                }
            }
        }

        private static int Clamp(int value) => Math.Clamp(value, -128, 127);
        private static byte Byte(int value) => (byte)Math.Clamp(value, 0, 255);
    }
}
