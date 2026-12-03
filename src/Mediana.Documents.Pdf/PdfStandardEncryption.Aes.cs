// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfStandardEncryption
    {
        private static PdfCryptMethod ReadMethod(PdfValue dictionary, PdfValue name, int version)
        {
            if (version < 4) { return PdfCryptMethod.Rc4; }
            if (name.Kind == PdfValueKind.Null || name.Name() == "Identity") { return PdfCryptMethod.Identity; }
            PdfValue filter = dictionary.Get("CF").Get(name.Text);
            if (filter.Kind != PdfValueKind.Dictionary) { throw new InvalidDataException("Missing PDF crypt filter: " + name.Text); }
            PdfValue method = filter.Get("CFM");
            return method.Kind == PdfValueKind.Null ? PdfCryptMethod.Identity : method.Name() switch
            {
                "None" => PdfCryptMethod.Identity,
                "V2" when version == 4 => PdfCryptMethod.Rc4,
                "AESV2" when version == 4 && (dictionary.Get("Length").Kind == PdfValueKind.Null || dictionary.Get("Length").Integer() == 128) => PdfCryptMethod.Aes128,
                "AESV3" when version == 5 => PdfCryptMethod.Aes256,
                _ => throw new NotSupportedException("Unsupported PDF crypt filter method: " + method.Text)
            };
        }

        private static byte[] ModernKey(PdfValue encryption, int revision, bool encryptMetadata, CancellationToken token)
        {
            PdfValue length = encryption.Get("Length");
            if (length.Kind != PdfValueKind.Null && length.Integer() != 256)
            { throw new InvalidDataException("Invalid PDF encryption key length."); }
            ReadOnlySpan<byte> user = Credential(encryption, "U", 48), owner = Credential(encryption, "O", 48);
            ReadOnlySpan<byte> userKey = Credential(encryption, "UE", 32), ownerKey = Credential(encryption, "OE", 32);
            ReadOnlySpan<byte> encryptedPermissions = Credential(encryption, "Perms", 16);
            Span<byte> hash = stackalloc byte[32];
            PasswordHash(user[32..40], [], revision, hash, token);
            ReadOnlySpan<byte> encryptedKey;
            if (CryptographicOperations.FixedTimeEquals(user[..32], hash))
            {
                PasswordHash(user[40..48], [], revision, hash, token);
                encryptedKey = userKey;
            }
            else
            {
                PasswordHash(owner[32..40], user, revision, hash, token);
                if (!CryptographicOperations.FixedTimeEquals(owner[..32], hash)) { throw new NotSupportedException("The PDF requires a password."); }
                PasswordHash(owner[40..48], user, revision, hash, token);
                encryptedKey = ownerKey;
            }
            using Aes aes = Aes.Create();
            aes.Key = hash.ToArray();
            Span<byte> iv = stackalloc byte[16];
            iv.Clear();
            byte[] key = aes.DecryptCbc(encryptedKey, iv, PaddingMode.None);
            aes.Key = key;
            Span<byte> permissions = stackalloc byte[16];
            aes.DecryptEcb(encryptedPermissions, permissions, PaddingMode.None);
            if (BinaryPrimitives.ReadUInt32LittleEndian(permissions) != PermissionBits(encryption.Get("P"))
                || BinaryPrimitives.ReadUInt32LittleEndian(permissions[4..]) != uint.MaxValue || !permissions[9..12].SequenceEqual("adb"u8)
                || permissions[8] != (encryptMetadata ? (byte)'T' : (byte)'F'))
            { throw new InvalidDataException("Invalid PDF encrypted permissions block."); }
            return key;
        }

        private static ReadOnlySpan<byte> Credential(PdfValue dictionary, string name, int expectedLength)
        {
            PdfValue credential = dictionary.Get(name);
            if (credential.Kind != PdfValueKind.String || credential.Bytes.Length != expectedLength)
            { throw new InvalidDataException("Invalid PDF Standard encryption credential: " + name); }
            return credential.Bytes;
        }

        private static void PasswordHash(ReadOnlySpan<byte> salt, ReadOnlySpan<byte> user, int revision, Span<byte> result, CancellationToken token)
        {
            Span<byte> initial = stackalloc byte[salt.Length + user.Length];
            salt.CopyTo(initial);
            user.CopyTo(initial[salt.Length..]);
            if (revision == 5) { SHA256.HashData(initial, result); return; }
            Span<byte> hash = stackalloc byte[64];
            int size = SHA256.HashData(initial, hash);
            Span<byte> repeated = stackalloc byte[64 * (hash.Length + user.Length)];
            Span<byte> encrypted = stackalloc byte[repeated.Length];
            using Aes aes = Aes.Create();
            int round = 0;
            byte last;
            do
            {
                token.ThrowIfCancellationRequested();
                int groupSize = size + user.Length;
                hash[..size].CopyTo(repeated);
                user.CopyTo(repeated[size..]);
                for (int filled = groupSize; filled < groupSize * 64; filled *= 2)
                { repeated[..filled].CopyTo(repeated[filled..]); }
                aes.Key = hash[..16].ToArray();
                int count = aes.EncryptCbc(repeated[..(groupSize * 64)], hash[16..32], encrypted, PaddingMode.None);
                int sum = 0;
                foreach (byte b in encrypted[..16]) { sum += b; }
                size = (sum % 3) switch
                {
                    0 => SHA256.HashData(encrypted[..count], hash),
                    1 => SHA384.HashData(encrypted[..count], hash),
                    _ => SHA512.HashData(encrypted[..count], hash)
                };
                last = encrypted[count - 1];
                round++;
            } while (round < 64 || last > round - 32);
            hash[..32].CopyTo(result);
        }

        private static ReadOnlyMemory<byte> DecryptAes(ReadOnlySpan<byte> data, ReadOnlySpan<byte> key, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            const int blockSize = 16;
            if (data.Length < 2 * blockSize || data.Length % blockSize != 0)
            { throw new InvalidDataException("Invalid PDF AES ciphertext length."); }
            using Aes aes = Aes.Create();
            aes.Key = key.ToArray();
            byte[] output = new byte[data.Length - blockSize];
            aes.DecryptCbc(data[blockSize..], data[..blockSize], output, PaddingMode.None);
            token.ThrowIfCancellationRequested();
            int padding = output[^1];
            if (padding is < 1 or > blockSize || output.AsSpan(output.Length - padding).ContainsAnyExcept((byte)padding))
            { throw new InvalidDataException("Invalid PDF AES padding."); }
            return output.AsMemory(0, output.Length - padding);
        }
    }
}
