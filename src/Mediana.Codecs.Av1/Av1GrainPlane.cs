// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal readonly record struct Av1GrainPlane(int SubX, int SubY, int StripeStride, int StripeOffset, int TailOffset, int NoiseStride, int NoiseOffset);
}
