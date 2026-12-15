// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Mediana.Streaming.Rtp
{
    internal class SrtpAesCm : SrtpHmac
    {
        private const int ShortPacketBytes = 4 * BlockSize;
        private const int PacketsPerBatch = 16;
        private readonly ICryptoTransform encrypt;
        private readonly byte[] counterBase = new byte[BlockSize];
        private readonly byte[] counters = new byte[128 * BlockSize];
        private long batchStart = -1;

        internal SrtpAesCm(Aes aes, ReadOnlySpan<byte> key, ReadOnlySpan<byte> authentication,
            ReadOnlySpan<byte> salt, uint source, bool control)
            : base(authentication, control)
        {
            bool initialized = false;
            try
            {
                aes.SetKey(key);
                salt.CopyTo(counterBase);
                uint high = BinaryPrimitives.ReadUInt32BigEndian(counterBase.AsSpan(4)) ^ source;
                BinaryPrimitives.WriteUInt32BigEndian(counterBase.AsSpan(4), high);
                encrypt = aes.CreateEncryptor();
                initialized = true;
            }
            finally
            {
                if (!initialized)
                {
                    Dispose();
                }
            }
        }

        protected override void Transform(ReadOnlySpan<byte> header, Span<byte> body, long index)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(body.Length, BlockSize * (1 << 16));
            if (body.IsEmpty)
            {
                return;
            }
            if (body.Length <= ShortPacketBytes)
            {
                long first = index & -PacketsPerBatch;
                if (batchStart != first)
                {
                    PrepareBatch(first);
                }
                Xor(body, counters.AsSpan((int)(index - first) * ShortPacketBytes));
                return;
            }

            batchStart = -1;
            int counter = 0;
            while (!body.IsEmpty)
            {
                int count = Math.Min(body.Length, counters.Length);
                int bytes = (count + BlockSize - 1) & -BlockSize;
                FillCounters(counters.AsSpan(0, bytes), index, counter);
                encrypt.TransformBlock(counters, 0, bytes, counters, 0);
                Xor(body[..count], counters);
                counter += bytes / BlockSize;
                body = body[count..];
            }
        }

        // The SSRC and key are fixed for this context. One AES call covers adjacent packet indices.
        private void PrepareBatch(long first)
        {
            batchStart = -1;
            for (int i = 0; i < PacketsPerBatch; i++)
            {
                FillCounters(counters.AsSpan(i * ShortPacketBytes, ShortPacketBytes), first + i, 0);
            }
            encrypt.TransformBlock(counters, 0, ShortPacketBytes * PacketsPerBatch, counters, 0);
            batchStart = first;
        }

        private void FillCounters(Span<byte> blocks, long index, int counter)
        {
            ReadOnlySpan<byte> prefix = counterBase.AsSpan(0, 8);
            ulong low = BinaryPrimitives.ReadUInt64BigEndian(counterBase.AsSpan(8)) ^ ((ulong)index << 16);
            for (int i = 0; i < blocks.Length; i += BlockSize)
            {
                prefix.CopyTo(blocks[i..]);
                BinaryPrimitives.WriteUInt64BigEndian(blocks[(i + 8)..], low | (uint)counter++);
            }
        }

        protected override void Release()
        {
            CryptographicOperations.ZeroMemory(counterBase);
            CryptographicOperations.ZeroMemory(counters);
            encrypt?.Dispose();
        }
    }
}
