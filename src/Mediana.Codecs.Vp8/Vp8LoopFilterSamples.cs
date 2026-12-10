// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Vp8
{
    internal struct Vp8LoopFilterSamples
    {
        public Vector128<short> P3;
        public Vector128<short> P2;
        public Vector128<short> P1;
        public Vector128<short> P0;
        public Vector128<short> Q0;
        public Vector128<short> Q1;
        public Vector128<short> Q2;
        public Vector128<short> Q3;
    }
}
