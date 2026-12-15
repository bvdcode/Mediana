// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Mediana.Streaming.Rtp
{
    /// <summary>RFC 3711 AES-CM and HMAC-SHA1-80, with the default key derivation rate of zero.</summary>
    internal class SrtpCipher : IDisposable
    {
        internal const int TagLength = 10;
        private const int BlockSize = 16;
        private const int SaltSize = 14;
        private const int AuthKeySize = 20;
        private readonly ICryptoTransform encrypt;
        private readonly IncrementalHash mac;
        private readonly byte[] salt;
        private readonly byte[] counters = new byte[128 * BlockSize];
        private bool disposed;

        private SrtpCipher(Aes aes, ReadOnlySpan<byte> session)
        {
            aes.SetKey(session[..BlockSize]);
            salt = session.Slice(3 * BlockSize, SaltSize).ToArray();
            mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA1, session.Slice(BlockSize, AuthKeySize));
            bool initialized = false;
            try
            {
                encrypt = aes.CreateEncryptor();
                initialized = true;
            }
            finally
            {
                if (!initialized)
                {
                    mac.Dispose();
                }
            }
        }

        internal static (SrtpCipher Media, SrtpCipher Control) Create(ReadOnlySpan<byte> key, ReadOnlySpan<byte> salt)
        {
            if (key.Length != BlockSize || salt.Length != SaltSize)
            {
                throw new ArgumentException("AES_CM_128_HMAC_SHA1_80 requires a 16-byte key and a 14-byte salt.");
            }
            using Aes aes = Aes.Create();
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            aes.SetKey(key);

            // RFC 3711 §4.3. Counter blocks for encryption, two blocks of authentication key and salt.
            ReadOnlySpan<byte> labels = [0, 1, 1, 2, 3, 4, 4, 5];
            Span<byte> material = stackalloc byte[8 * BlockSize];
            material.Clear();
            for (int i = 0; i < labels.Length; i++)
            {
                Span<byte> block = material.Slice(i * BlockSize, BlockSize);
                salt.CopyTo(block);
                block[7] ^= labels[i];
                if (i > 0 && labels[i] == labels[i - 1])
                {
                    block[^1] = 1;
                }
            }
            SrtpCipher? media = null;
            bool initialized = false;
            try
            {
                aes.EncryptEcb(material, material, PaddingMode.None);
                media = new(aes, material);
                SrtpCipher control = new(aes, material[(4 * BlockSize)..]);
                initialized = true;
                return (media, control);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(material);
                if (!initialized)
                {
                    media?.Dispose();
                }
            }
        }

        internal void Authenticate(ReadOnlySpan<byte> packet, uint? rollover, Span<byte> tag)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            mac.AppendData(packet);
            if (rollover is uint counter)
            {
                Span<byte> roc = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(roc, counter);
                mac.AppendData(roc);
            }
            Span<byte> full = stackalloc byte[AuthKeySize];
            mac.GetHashAndReset(full);
            full[..TagLength].CopyTo(tag);
        }

        internal bool Verify(ReadOnlySpan<byte> packet, uint? rollover)
        {
            Span<byte> expected = stackalloc byte[TagLength];
            Authenticate(packet[..^TagLength], rollover, expected);
            return CryptographicOperations.FixedTimeEquals(packet[^TagLength..], expected);
        }

        internal void Transform(Span<byte> body, uint source, long index)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(body.Length, BlockSize * (1 << 16));
            Span<byte> iv = stackalloc byte[BlockSize];
            salt.CopyTo(iv);
            uint high = BinaryPrimitives.ReadUInt32BigEndian(iv[4..]) ^ source;
            BinaryPrimitives.WriteUInt32BigEndian(iv[4..], high);
            iv[14..].Clear();
            ulong low = BinaryPrimitives.ReadUInt64BigEndian(iv[8..]) ^ ((ulong)index << 16);
            int counter = 0;
            while (!body.IsEmpty)
            {
                int count = Math.Min(body.Length, counters.Length);
                int bytes = (count + BlockSize - 1) & -BlockSize;
                for (int i = 0; i < bytes; i += BlockSize)
                {
                    iv[..8].CopyTo(counters.AsSpan(i));
                    BinaryPrimitives.WriteUInt64BigEndian(counters.AsSpan(i + 8), low | (uint)counter++);
                }
                encrypt.TransformBlock(counters, 0, bytes, counters, 0);
                Xor(body[..count], counters);
                body = body[count..];
            }
        }

        private static void Xor(Span<byte> bytes, ReadOnlySpan<byte> mask)
        {
            int i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                for (; i <= bytes.Length - Vector<byte>.Count; i += Vector<byte>.Count)
                {
                    (new Vector<byte>(bytes[i..]) ^ new Vector<byte>(mask[i..])).CopyTo(bytes[i..]);
                }
            }
            for (; i < bytes.Length; i++)
            {
                bytes[i] ^= mask[i];
            }
        }

        public void Dispose()
        {
            if (!disposed)
            {
                disposed = true;
                CryptographicOperations.ZeroMemory(salt);
                CryptographicOperations.ZeroMemory(counters);
                mac.Dispose();
                encrypt.Dispose();
            }
            GC.SuppressFinalize(this);
        }
    }
}
