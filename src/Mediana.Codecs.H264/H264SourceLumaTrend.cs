// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal class H264SourceLumaTrend
    {
        private const int GridSide = 24;
        private const int RegionsPerSide = 4;
        private const int RegionSide = GridSide / RegionsPerSide;
        private const int SamplesPerRegion = RegionSide * RegionSide;
        private const int FrameSamples = GridSide * GridSide;
        private const int Window = 8;
        private const int RegionCount = RegionsPerSide * RegionsPerSide;
        private readonly byte[] recent = new byte[Window * FrameSamples];
        private int next;
        private int count;
        private int hold;

        internal bool Observe(VideoFrame input, bool keyFrame, CancellationToken token)
        {
            if (keyFrame)
            {
                count = 0;
                next = 0;
                hold = 0;
            }

            Span<byte> current = stackalloc byte[FrameSamples];
            TakeSamples(input, current, token);
            int previous = (next + Window - 1) % Window;
            int distance = count;
            (bool immediate, bool shortMotion) = count != 0
                ? CompareSamples(current, recent.AsSpan(previous * FrameSamples, FrameSamples))
                : (false, false);
            (bool trend, bool longMotion) = distance > 1
                ? CompareSamples(current, recent.AsSpan(((next + Window - distance) % Window) * FrameSamples, FrameSamples))
                : (false, false);
            hold = immediate || trend ? 4 : Math.Max(0, hold - 1);
            bool restrict = hold != 0 || !(shortMotion || longMotion);

            current.CopyTo(recent.AsSpan(next * FrameSamples, FrameSamples));
            next = (next + 1) % Window;
            count = Math.Min(count + 1, Window);
            return restrict;
        }

        private static void TakeSamples(VideoFrame input, Span<byte> samples, CancellationToken token)
        {
            int width = input.Format.Width;
            int height = input.Format.Height;
            for (int row = 0; row < GridSide; row++)
            {
                token.ThrowIfCancellationRequested();
                int y = (2 * row + 1) * height / (2 * GridSide);
                ReadOnlySpan<byte> source = input.GetRow(0, y);
                for (int column = 0; column < GridSide; column++)
                {
                    int x = (2 * column + 1) * width / (2 * GridSide);
                    samples[row * GridSide + column] = source[x];
                }
            }
        }

        private static (bool Uniform, bool Motion) CompareSamples(ReadOnlySpan<byte> current, ReadOnlySpan<byte> older)
        {
            int rises = 0;
            int falls = 0;
            int mixed = 0;
            for (int regionY = 0; regionY < GridSide; regionY += RegionSide)
            {
                for (int regionX = 0; regionX < GridSide; regionX += RegionSide)
                {
                    int sum = 0;
                    int absolute = 0;
                    for (int y = regionY; y < regionY + RegionSide; y++)
                    {
                        for (int x = regionX; x < regionX + RegionSide; x++)
                        {
                            int sample = y * GridSide + x;
                            int change = Math.Clamp(current[sample] - older[sample], -8, 8);
                            sum += change;
                            absolute += Math.Abs(change);
                        }
                    }

                    mixed += Convert.ToInt32(absolute - Math.Abs(sum) >= SamplesPerRegion);
                    rises += Convert.ToInt32(sum >= SamplesPerRegion / 4);
                    falls += Convert.ToInt32(sum <= -SamplesPerRegion / 4);
                }
            }

            bool uniform = Math.Max(rises, falls) >= RegionCount * 3 / 4 && Math.Min(rises, falls) <= RegionCount / 8;
            return (uniform, mixed >= RegionCount / 4);
        }
    }
}
