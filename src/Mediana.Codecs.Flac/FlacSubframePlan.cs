// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Flac
{
    internal readonly record struct FlacSubframePlan(int Type, int Precision, int WastedBits, int BitCount,
        int PartitionOrder = 0, int ParameterBits = 0, uint RiceParameters = 0, int PredictionShift = 0);
}
