// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;

namespace Mediana.Streaming.Rtp
{
    internal class SrtpAesCm : SrtpCipher
    {
        private readonly bool control;
        private const int ShortPacketBytes = 4 * BlockSize;
        private const int PacketsPerBatch = 16;
        private const int CombinedMacBytes = 256;
        private readonly ICryptoTransform encrypt;
        private readonly IncrementalHash mac;
        private readonly byte[] counterBase = new byte[BlockSize];
        private readonly byte[] counters = new byte[128 * BlockSize];
        private long batchStart = -1;
        private bool disposed;

        internal SrtpAesCm(Aes aes, ReadOnlySpan<byte> key, ReadOnlySpan<byte> authentication,
            ReadOnlySpan<byte> salt, uint source, bool control)
        {
            this.control = control;
            aes.SetKey(key);
            salt.CopyTo(counterBase);
            uint high = BinaryPrimitives.ReadUInt32BigEndian(counterBase.AsSpan(4)) ^ source;
            BinaryPrimitives.WriteUInt32BigEndian(counterBase.AsSpan(4), high);
            mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA1, authentication);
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

        internal override void Protect(Span<byte> datagram, int length, int headerLength, long index)
        {
            Transform(datagram[headerLength..length], index);
            int authenticated = control ? length + sizeof(uint) : length;
            Authenticate(datagram[..authenticated], control ? null : (uint)(index >> 16), datagram[authenticated..]);
        }

        internal override bool TryUnprotect(Span<byte> datagram, int length, int headerLength, long index)
        {
            int authenticated = control ? length + sizeof(uint) : length;
            Span<byte> expected = stackalloc byte[AuthKeySize];
            expected = expected[..(datagram.Length - authenticated)];
            Authenticate(datagram[..authenticated], control ? null : (uint)(index >> 16), expected);
            if (!CryptographicOperations.FixedTimeEquals(datagram[authenticated..], expected))
            {
                return false;
            }
            Transform(datagram[headerLength..length], index);
            return true;
        }

        private void Authenticate(ReadOnlySpan<byte> packet, uint? rollover, Span<byte> tag)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (rollover is uint counter && packet.Length <= CombinedMacBytes - sizeof(uint))
            {
                Span<byte> combined = stackalloc byte[CombinedMacBytes];
                packet.CopyTo(combined);
                BinaryPrimitives.WriteUInt32BigEndian(combined[packet.Length..], counter);
                mac.AppendData(combined[..(packet.Length + sizeof(uint))]);
            }
            else
            {
                mac.AppendData(packet);
                if (rollover is uint value)
                {
                    Span<byte> roc = stackalloc byte[sizeof(uint)];
                    BinaryPrimitives.WriteUInt32BigEndian(roc, value);
                    mac.AppendData(roc);
                }
            }
            Span<byte> full = stackalloc byte[AuthKeySize];
            mac.GetHashAndReset(full);
            full[..tag.Length].CopyTo(tag);
        }

        private void Transform(Span<byte> body, long index)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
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
            if (Vector128.IsHardwareAccelerated && i <= bytes.Length - Vector128<byte>.Count)
            {
                (Vector128.Create<byte>(bytes[i..]) ^ Vector128.Create(mask[i..])).CopyTo(bytes[i..]);
                i += Vector128<byte>.Count;
            }
            for (; i < bytes.Length; i++)
            {
                bytes[i] ^= mask[i];
            }
        }

        public override void Dispose()
        {
            if (!disposed)
            {
                disposed = true;
                CryptographicOperations.ZeroMemory(counterBase);
                CryptographicOperations.ZeroMemory(counters);
                mac.Dispose();
                encrypt.Dispose();
            }
            GC.SuppressFinalize(this);
        }
    }
}
