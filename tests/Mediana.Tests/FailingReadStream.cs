// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    internal class FailingReadStream(byte[] data, bool seekable = true) : MeteredReadStream(data)
    {
        internal Exception? Failure { get; set; } = new IOException("The read failed.");
        internal int FailureOffset { get; init; }

        public override bool CanSeek => seekable && base.CanSeek;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Failure is null)
            {
                return base.ReadAsync(buffer, cancellationToken);
            }
            if (Position >= FailureOffset)
            {
                return ValueTask.FromException<int>(Failure);
            }
            int count = (int)Math.Min(buffer.Length, FailureOffset - Position);
            return base.ReadAsync(buffer[..count], cancellationToken);
        }
    }
}
