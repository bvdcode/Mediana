// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;

namespace Mediana.Streaming.Rtp
{
    internal abstract class SrtpCipher : IDisposable
    {
        protected const int BlockSize = 16;
        protected const int AuthKeySize = 20;

        internal static (SrtpCipher Media, SrtpCipher Control) Create(SrtpProtectionProfile profile,
            ReadOnlySpan<byte> key, ReadOnlySpan<byte> salt, uint source)
        {
            ArgumentNullException.ThrowIfNull(profile);
            if (key.Length != profile.MasterKeyLength || salt.Length != profile.MasterSaltLength)
            {
                throw new ArgumentException($"{profile.Name} requires a {profile.MasterKeyLength}-byte key and a {profile.MasterSaltLength}-byte salt.");
            }

            if (!profile.IsSupported)
            {
                throw new PlatformNotSupportedException($"{profile.Name} is unavailable on this platform.");
            }

            using Aes aes = Aes.Create();
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            aes.SetKey(key);

            // RFC 3711 §4.3 and RFC 6188. At KDR zero a label and block counter select each PRF block.
            ReadOnlySpan<byte> labels = (profile.Mode == SrtpCipherMode.Gcm, key.Length == BlockSize) switch
            {
                (false, true) => [0, 1, 1, 2, 3, 4, 4, 5],
                (false, false) => [0, 0, 1, 1, 2, 3, 3, 4, 4, 5],
                (true, true) => [0, 2, 3, 5],
                (true, false) => [0, 0, 2, 3, 3, 5]
            };
            Span<byte> material = stackalloc byte[labels.Length * BlockSize];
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
                int half = material.Length / 2;
                media = CreateContext(aes, profile, material[..half], source, false);
                SrtpCipher control = CreateContext(aes, profile, material[half..], source, true);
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

        private static SrtpCipher CreateContext(Aes aes, SrtpProtectionProfile profile, ReadOnlySpan<byte> material,
            uint source, bool control)
        {
            ReadOnlySpan<byte> key = material[..profile.MasterKeyLength];
            ReadOnlySpan<byte> salt = material[^BlockSize..][..profile.MasterSaltLength];
            return profile.Mode switch
            {
                SrtpCipherMode.Counter => new SrtpAesCm(aes, key, material[^(3 * BlockSize)..][..AuthKeySize], salt, source, control),
                SrtpCipherMode.F8 => new SrtpAesF8(aes, key, material[^(3 * BlockSize)..][..AuthKeySize], salt, control),
                SrtpCipherMode.Gcm => new SrtpAesGcm(key, salt, source, control),
                _ => throw new ArgumentOutOfRangeException(nameof(profile))
            };
        }

        internal abstract void Protect(Span<byte> datagram, int length, int headerLength, long index);
        internal abstract bool TryUnprotect(Span<byte> datagram, int length, int headerLength, long index);
        public abstract void Dispose();
    }
}
