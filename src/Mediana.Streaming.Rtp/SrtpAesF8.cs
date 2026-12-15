// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Mediana.Streaming.Rtp
{
    internal class SrtpAesF8 : SrtpHmac
    {
        private readonly ICryptoTransform mask;
        private readonly ICryptoTransform feedback;
        private readonly byte[] iv = new byte[BlockSize];
        private readonly byte[] previous = new byte[BlockSize];
        private readonly byte[] blocks = new byte[128 * BlockSize];
        private long remainingBlocks = 1L << 32;

        internal SrtpAesF8(Aes aes, ReadOnlySpan<byte> key, ReadOnlySpan<byte> authentication, ReadOnlySpan<byte> salt, bool control)
            : base(authentication, control)
        {
            Span<byte> maskedKey = stackalloc byte[BlockSize];
            bool initialized = false;
            try
            {
                salt.CopyTo(maskedKey);
                maskedKey[salt.Length..].Fill(0x55);
                Xor(maskedKey, key);
                aes.Mode = CipherMode.ECB;
                aes.SetKey(maskedKey);
                mask = aes.CreateEncryptor();
                aes.Mode = CipherMode.CBC;
                aes.IV = iv;
                aes.SetKey(key);
                feedback = aes.CreateEncryptor();
                initialized = true;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(maskedKey);
                if (!initialized)
                {
                    Dispose();
                }
            }
        }

        protected override void Transform(ReadOnlySpan<byte> header, Span<byte> body, long index)
        {
            if (body.IsEmpty)
            {
                return;
            }
            long count = 1 + (body.Length - 1) / BlockSize;
            if (count > remainingBlocks)
            {
                throw new InvalidOperationException("The SRTP AES-f8 keystream limit was reached. A new key is required.");
            }
            remainingBlocks -= count;
            if (Control)
            {
                iv.AsSpan(0, 4).Clear();
                BinaryPrimitives.WriteUInt32BigEndian(iv.AsSpan(4), 0x80000000u | (uint)index);
                header[..8].CopyTo(iv.AsSpan(8));
            }
            else
            {
                header[..12].CopyTo(iv);
                iv[0] = 0;
                BinaryPrimitives.WriteUInt32BigEndian(iv.AsSpan(12), (uint)(index >> 16));
            }
            mask.TransformBlock(iv, 0, BlockSize, iv, 0);
            // RFC 3711 §4.1.2.1. Zero-IV CBC on (masked IV xor j) supplies the feedback from S(j-1).
            uint tail = BinaryPrimitives.ReadUInt32BigEndian(iv.AsSpan(12));
            uint counter = 0;
            bool first = true;
            while (!body.IsEmpty)
            {
                int bytes = Math.Min(body.Length, blocks.Length);
                int rounded = (bytes + BlockSize - 1) & -BlockSize;
                for (int offset = 0; offset < rounded; offset += BlockSize)
                {
                    iv.AsSpan(0, 12).CopyTo(blocks.AsSpan(offset));
                    BinaryPrimitives.WriteUInt32BigEndian(blocks.AsSpan(offset + 12), tail ^ counter++);
                }
                // Cancel the provider's CBC chaining value at the first block of each independent packet.
                if (first)
                {
                    Xor(blocks.AsSpan(0, BlockSize), previous);
                    first = false;
                }
                feedback.TransformBlock(blocks, 0, rounded, blocks, 0);
                if (bytes == body.Length)
                {
                    blocks.AsSpan(rounded - BlockSize, BlockSize).CopyTo(previous);
                }
                Xor(body[..bytes], blocks);
                body = body[bytes..];
            }
        }

        protected override void Release()
        {
            CryptographicOperations.ZeroMemory(iv);
            CryptographicOperations.ZeroMemory(blocks);
            CryptographicOperations.ZeroMemory(previous);
            mask?.Dispose();
            feedback?.Dispose();
        }
    }
}
