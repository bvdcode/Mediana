// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Metadata;

namespace Mediana.Codecs.Vc3
{
    internal static class Vc3MacroblockLayout
    {
        private static readonly Vc3BlockPosition[] Blocks422 =
        [
            new(0, 0, 0), new(0, 8, 0), new(1, 0, 0), new(2, 0, 0),
            new(0, 0, 8), new(0, 8, 8), new(1, 0, 8), new(2, 0, 8),
        ];
        private static readonly Vc3BlockPosition[] Blocks444 =
        [
            new(0, 0, 0), new(0, 8, 0), new(1, 0, 0), new(1, 8, 0), new(2, 0, 0), new(2, 8, 0),
            new(0, 0, 8), new(0, 8, 8), new(1, 0, 8), new(1, 8, 8), new(2, 0, 8), new(2, 8, 8),
        ];
        private static readonly Vc3BlockPosition[] BlocksAlpha =
        [
            new(3, 0, 0), new(3, 8, 0), new(3, 0, 8), new(3, 8, 8),
        ];

        internal static ReadOnlySpan<Vc3BlockPosition> Alpha => BlocksAlpha;

        internal static ReadOnlySpan<Vc3BlockPosition> GetVideo(VideoChromaSampling sampling) => sampling switch
        {
            VideoChromaSampling.Sampling420 => Blocks422.AsSpan(0, 6),
            VideoChromaSampling.Sampling422 => Blocks422,
            VideoChromaSampling.Sampling444 => Blocks444,
            _ => throw new InvalidOperationException("The VC-3 sampling mode is invalid."),
        };
    }
}
