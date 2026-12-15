// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal interface IRtpNalSource<TSelf> where TSelf : struct, IRtpNalSource<TSelf>
    {
        static abstract int HeaderBytes { get; }
        bool IsComplete { get; }
        bool TryRead(out ReadOnlyMemory<byte> unit);
        void WriteFragmentHeader(Span<byte> destination, byte flags);
        void IncludeInAggregation(in TSelf next);
        void WriteAggregationHeader(Span<byte> destination);
    }
}
