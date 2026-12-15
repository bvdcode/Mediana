// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;

namespace Mediana.Streaming.Rtp
{
    internal abstract class SrtpHmac : SrtpCipher
    {
        private const int CombinedMacBytes = 256;
        private readonly IncrementalHash mac;
        private bool disposed;

        protected SrtpHmac(ReadOnlySpan<byte> authentication, bool control)
        {
            Control = control;
            mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA1, authentication);
        }

        protected bool Control { get; }

        protected abstract void Transform(ReadOnlySpan<byte> header, Span<byte> body, long index);
        protected abstract void Release();

        internal override void Protect(Span<byte> datagram, int length, int headerLength, long index)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Transform(datagram[..headerLength], datagram[headerLength..length], index);
            int authenticated = Control ? length + sizeof(uint) : length;
            Span<byte> full = stackalloc byte[AuthKeySize];
            Authenticate(datagram[..authenticated], Control ? null : (uint)(index >> 16), full);
            full[..(datagram.Length - authenticated)].CopyTo(datagram[authenticated..]);
        }

        internal override bool TryUnprotect(Span<byte> datagram, int length, int headerLength, long index)
        {
            int authenticated = Control ? length + sizeof(uint) : length;
            Span<byte> expected = stackalloc byte[AuthKeySize];
            Authenticate(datagram[..authenticated], Control ? null : (uint)(index >> 16), expected);
            ReadOnlySpan<byte> tag = datagram[authenticated..];
            if (!CryptographicOperations.FixedTimeEquals(tag, expected[..tag.Length]))
            {
                return false;
            }
            Transform(datagram[..headerLength], datagram[headerLength..length], index);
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
            mac.GetHashAndReset(tag);
        }

        protected static void Xor(Span<byte> bytes, ReadOnlySpan<byte> mask)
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
                mac.Dispose();
                Release();
            }
            GC.SuppressFinalize(this);
        }
    }
}
