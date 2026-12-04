// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Core.Video
{
    internal static class ResizeGeometry
    {
        public static SampleAspectRatio? PreserveDisplayAspect(VideoFormat source, int width, int height)
        {
            if (!TryPreserveDisplayAspect(source, width, height, out SampleAspectRatio? aspect))
            {
                throw new NotSupportedException("The exact resized sample aspect ratio exceeds its signed 32-bit representation.");
            }
            return aspect;
        }

        public static bool TryPreserveDisplayAspect(VideoFormat source, int width, int height, out SampleAspectRatio? result)
        {
            result = null;
            if (source.SampleAspectRatio is not SampleAspectRatio aspect)
            {
                return true;
            }
            BigInteger numerator = (BigInteger)aspect.Numerator * source.Width * height;
            BigInteger denominator = (BigInteger)aspect.Denominator * source.Height * width;
            BigInteger divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
            numerator /= divisor;
            denominator /= divisor;
            if (numerator > int.MaxValue || denominator > int.MaxValue)
            {
                return false;
            }
            result = new SampleAspectRatio((int)numerator, (int)denominator);
            return true;
        }

        public static (int Width, int Height) FitEven(VideoFormat source, int maximumWidth, int maximumHeight)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maximumWidth, 2);
            ArgumentOutOfRangeException.ThrowIfLessThan(maximumHeight, 2);
            int width = Math.Min(source.Width, maximumWidth) & ~1;
            int height = Math.Min(source.Height, maximumHeight) & ~1;
            if ((long)source.Width * height > (long)source.Height * width)
            {
                height = Math.Max(2, (int)((long)source.Height * width / source.Width) & ~1);
            }
            else
            {
                width = Math.Max(2, (int)((long)source.Width * height / source.Height) & ~1);
            }
            return (width, height);
        }
    }
}
