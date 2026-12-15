// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Mediana.Streaming.Rtp
{
    /// <summary>RFC 7714 with the full authentication tag preceding the SRTCP index.</summary>
    internal class SrtpAesGcm : SrtpCipher
    {
        internal const int TagLength = 16;
        internal const int NonceLength = 12;
        private const int ControlAssociatedLength = 8 + sizeof(uint);
        private const int StackBytes = 2048;
        private readonly AesGcm cipher;
        private readonly byte[] nonceMask;
        private readonly bool control;

        internal SrtpAesGcm(ReadOnlySpan<byte> key, ReadOnlySpan<byte> salt, uint source, bool control)
        {
            this.control = control;
            cipher = new AesGcm(key, TagLength);
            nonceMask = salt.ToArray();
            BinaryPrimitives.WriteUInt32BigEndian(nonceMask.AsSpan(2), BinaryPrimitives.ReadUInt32BigEndian(salt[2..]) ^ source);
        }

        internal override void Protect(Span<byte> datagram, int length, int headerLength, long index)
        {
            Span<byte> nonce = stackalloc byte[NonceLength];
            WriteNonce(nonce, index);
            Span<byte> additional = stackalloc byte[ControlAssociatedLength];
            ReadOnlySpan<byte> associated = AssociatedData(datagram, headerLength, additional);
            Span<byte> body = datagram[headerLength..length];
            cipher.Encrypt(nonce, body, body, datagram.Slice(length, TagLength), associated);
        }

        internal override bool TryUnprotect(Span<byte> datagram, int length, int headerLength, long index)
        {
            Span<byte> nonce = stackalloc byte[NonceLength];
            WriteNonce(nonce, index);
            Span<byte> additional = stackalloc byte[ControlAssociatedLength];
            ReadOnlySpan<byte> associated = AssociatedData(datagram, headerLength, additional);
            Span<byte> body = datagram[headerLength..length];
            // A failed AEAD verification must leave the received datagram intact.
            byte[]? rental = null;
            Span<byte> plain = body.Length <= StackBytes
                ? stackalloc byte[body.Length]
                : (rental = ArrayPool<byte>.Shared.Rent(body.Length)).AsSpan(0, body.Length);
            try
            {
                cipher.Decrypt(nonce, body, datagram.Slice(length, TagLength), plain, associated);
                plain.CopyTo(body);
                return true;
            }
            catch (AuthenticationTagMismatchException)
            {
                return false;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
                if (rental is not null)
                {
                    ArrayPool<byte>.Shared.Return(rental);
                }
            }
        }

        private void WriteNonce(Span<byte> nonce, long index)
        {
            nonceMask.AsSpan(0, 4).CopyTo(nonce);
            ulong low = BinaryPrimitives.ReadUInt64BigEndian(nonceMask.AsSpan(4)) ^ (ulong)index;
            BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], low);
        }

        private ReadOnlySpan<byte> AssociatedData(ReadOnlySpan<byte> datagram, int headerLength, Span<byte> additional)
        {
            if (!control)
            {
                return datagram[..headerLength];
            }
            datagram[..8].CopyTo(additional);
            datagram[^sizeof(uint)..].CopyTo(additional[8..]);
            return additional;
        }

        public override void Dispose()
        {
            CryptographicOperations.ZeroMemory(nonceMask);
            cipher.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
