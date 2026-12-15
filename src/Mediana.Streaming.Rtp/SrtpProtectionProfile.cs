// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Mediana.Streaming.Rtp
{
    /// <summary>A negotiated SRTP and SRTCP suite without a master key identifier. All lengths are in bytes.</summary>
    public class SrtpProtectionProfile
    {
        internal const int DefaultTagLength = 10;
        private const int ShortTagLength = 4;

        public static SrtpProtectionProfile Aes128CmSha1Tag80 { get; } = new("AES_CM_128_HMAC_SHA1_80", 16, DefaultTagLength);
        public static SrtpProtectionProfile Aes128CmSha1Tag32 { get; } = new("AES_CM_128_HMAC_SHA1_32", 16, ShortTagLength);
        public static SrtpProtectionProfile Aes192CmSha1Tag80 { get; } = new("AES_192_CM_HMAC_SHA1_80", 24, DefaultTagLength);
        public static SrtpProtectionProfile Aes192CmSha1Tag32 { get; } = new("AES_192_CM_HMAC_SHA1_32", 24, ShortTagLength);
        public static SrtpProtectionProfile Aes256CmSha1Tag80 { get; } = new("AES_256_CM_HMAC_SHA1_80", 32, DefaultTagLength);
        public static SrtpProtectionProfile Aes256CmSha1Tag32 { get; } = new("AES_256_CM_HMAC_SHA1_32", 32, ShortTagLength);

        public static SrtpProtectionProfile F8Sha1Tag80 { get; } = new("F8_128_HMAC_SHA1_80", 16, DefaultTagLength, SrtpCipherMode.F8);
        public static SrtpProtectionProfile AeadAes128Gcm { get; } = new("AEAD_AES_128_GCM", 16);
        public static SrtpProtectionProfile AeadAes256Gcm { get; } = new("AEAD_AES_256_GCM", 32);

        private static readonly SrtpProtectionProfile[] Profiles =
        [
            Aes128CmSha1Tag80, Aes128CmSha1Tag32, Aes192CmSha1Tag80, Aes192CmSha1Tag32, Aes256CmSha1Tag80, Aes256CmSha1Tag32,
            F8Sha1Tag80, AeadAes128Gcm, AeadAes256Gcm
        ];

        private SrtpProtectionProfile(string name, int keyLength, int tagLength, SrtpCipherMode mode = SrtpCipherMode.Counter)
        {
            Name = name;
            MasterKeyLength = keyLength;
            Mode = mode;
            MasterSaltLength = 14;
            RtpOverhead = tagLength;
            RtcpOverhead = sizeof(uint) + DefaultTagLength;
            RtpKeyLifetime = keyLength == 16 ? 1L << 48 : 1L << 31;
        }

        private SrtpProtectionProfile(string name, int keyLength)
        {
            Name = name;
            MasterKeyLength = keyLength;
            MasterSaltLength = SrtpAesGcm.NonceLength;
            RtpOverhead = SrtpAesGcm.TagLength;
            RtcpOverhead = sizeof(uint) + SrtpAesGcm.TagLength;
            RtcpIndexOffset = SrtpAesGcm.TagLength;
            RtpKeyLifetime = 1L << 48;
            Mode = SrtpCipherMode.Gcm;
        }

        public string Name { get; }
        public int MasterKeyLength { get; }
        public int MasterSaltLength { get; }
        public int RtpOverhead { get; }
        public int RtcpOverhead { get; }
        public bool IsSupported => !OperatingSystem.IsBrowser() && (Mode != SrtpCipherMode.Gcm || AesGcm.IsSupported);
        internal long RtpKeyLifetime { get; }
        internal int RtcpIndexOffset { get; }
        internal SrtpCipherMode Mode { get; }

        /// <summary>Looks up a registered SDP crypto-suite name without choosing a substitute.</summary>
        public static bool TryParse(ReadOnlySpan<char> name, [NotNullWhen(true)] out SrtpProtectionProfile? profile)
        {
            foreach (SrtpProtectionProfile candidate in Profiles)
            {
                if (name.SequenceEqual(candidate.Name))
                {
                    profile = candidate;
                    return true;
                }
            }
            profile = null;
            return false;
        }
    }
}
