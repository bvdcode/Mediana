// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vc3
{
    internal class Vc3EntropyTables
    {
        private static readonly Lazy<Vc3EntropyTables>[] Families =
        [
            new(() => new(1)), new(() => new(2)), new(() => new(3)),
            new(() => new(4)), new(() => new(5)), new(() => new(6)),
        ];

        private Vc3EntropyTables(int family)
        {
            Amplitude = new(Vc3AmplitudeCodewords.Get(family));
            Run = new(Vc3RunCodewords.Get(family));
            Dc = new(Vc3DcCodewords.Get(family));
        }

        internal Vc3VlcTable Amplitude { get; }
        internal Vc3VlcTable Run { get; }
        internal Vc3VlcTable Dc { get; }

        internal static Vc3EntropyTables Get(int family) => Families[family - 1].Value;
    }
}
