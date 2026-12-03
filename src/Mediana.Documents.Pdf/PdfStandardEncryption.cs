// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfStandardEncryption(byte[] fileKey, PdfValue dictionary, int version, bool encryptMetadata)
    {
        private readonly PdfCryptMethod _strings = ReadMethod(dictionary, dictionary.Get("StrF"), version);

        private static ReadOnlySpan<byte> Padding =>
        [
            0x28, 0xbf, 0x4e, 0x5e, 0x4e, 0x75, 0x8a, 0x41, 0x64, 0x00, 0x4e, 0x56, 0xff, 0xfa, 0x01, 0x08,
            0x2e, 0x2e, 0x00, 0xb6, 0xd0, 0x68, 0x3e, 0x80, 0x2f, 0x0c, 0xa9, 0xfe, 0x64, 0x53, 0x69, 0x7a
        ];

        internal static PdfStandardEncryption Open(PdfValue encryption, PdfValue identifiers, CancellationToken token)
        {
            if (encryption.Get("Filter").Text != "Standard") { throw new NotSupportedException("Unsupported PDF security handler."); }
            int version = encryption.Get("V").Integer(), revision = encryption.Get("R").Integer();
            if ((version, revision) is not ((1, 2) or (1, 3) or (2, 3) or (4, 4) or (5, 5) or (5, 6)))
            { throw new NotSupportedException(FormattableString.Invariant($"Unsupported PDF Standard encryption (/V {version}, /R {revision}).")); }
            PdfValue metadata = encryption.Get("EncryptMetadata");
            if (version >= 4 && metadata.Kind is not (PdfValueKind.Null or PdfValueKind.Boolean))
            { throw new InvalidDataException("Invalid PDF EncryptMetadata value."); }
            bool encryptMetadata = version < 4 || metadata.Kind == PdfValueKind.Null || metadata.Number != 0;
            byte[] key = version == 5 ? ModernKey(encryption, revision, encryptMetadata, token)
                : LegacyKey(encryption, identifiers, version, revision, encryptMetadata, token);
            return new(key, encryption, version, encryptMetadata);
        }

        private static byte[] LegacyKey(PdfValue encryption, PdfValue identifiers, int version, int revision, bool encryptMetadata, CancellationToken token)
        {
            PdfValue declaredLength = encryption.Get("Length");
            int length = version == 1 ? 40 : declaredLength.Kind == PdfValueKind.Null ? (version == 4 ? 128 : 40) : declaredLength.Integer();
            if (length is < 40 or > 128 || length % 8 != 0 || (revision == 2 && length != 40))
            { throw new InvalidDataException("Invalid PDF encryption key length."); }
            length /= 8;
            byte[] owner = encryption.Get("O").Bytes, user = encryption.Get("U").Bytes;
            if (owner.Length != 32 || user.Length != 32 || identifiers.Items.Length == 0 || identifiers.Items[0].Kind != PdfValueKind.String)
            { throw new InvalidDataException("Invalid PDF Standard encryption credentials or file identifier."); }
            byte[] id = identifiers.Items[0].Bytes;
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            Span<byte> key = stackalloc byte[length];
            uint permissions = PermissionBits(encryption.Get("P"));
            Compute(Padding, key);
            if (Matches(key)) { return key.ToArray(); }

            Span<byte> ownerKey = stackalloc byte[16];
            MD5.HashData(Padding, ownerKey);
            if (revision >= 3)
            {
                for (int round = 0; round < 50; round++) { hash.AppendData(ownerKey); hash.GetHashAndReset(ownerKey); }
            }
            Span<byte> candidate = stackalloc byte[32];
            owner.CopyTo(candidate);
            if (revision == 2) { ApplyRc4(candidate, ownerKey[..length], token); }
            else { Rc4Rounds(candidate, ownerKey[..length], reverse: true, token); }
            Compute(candidate, key);
            if (Matches(key)) { return key.ToArray(); }
            throw new NotSupportedException("The PDF requires a password.");

            void Compute(ReadOnlySpan<byte> paddedPassword, Span<byte> destination)
            {
                Span<byte> permissionBytes = stackalloc byte[4], digest = stackalloc byte[16];
                BinaryPrimitives.WriteUInt32LittleEndian(permissionBytes, permissions);
                hash.AppendData(paddedPassword);
                hash.AppendData(owner);
                hash.AppendData(permissionBytes);
                hash.AppendData(id);
                if (!encryptMetadata) { hash.AppendData([255, 255, 255, 255]); }
                hash.GetHashAndReset(digest);
                if (revision >= 3)
                {
                    for (int round = 0; round < 50; round++)
                    {
                        hash.AppendData(digest[..length]);
                        hash.GetHashAndReset(digest);
                    }
                }
                digest[..length].CopyTo(destination);
            }

            bool Matches(ReadOnlySpan<byte> candidateKey)
            {
                Span<byte> check = stackalloc byte[32];
                if (revision == 2)
                {
                    Padding.CopyTo(check);
                    ApplyRc4(check, candidateKey, token);
                    return CryptographicOperations.FixedTimeEquals(check, user);
                }
                hash.AppendData(Padding);
                hash.AppendData(id);
                hash.GetHashAndReset(check[..16]);
                Rc4Rounds(check[..16], candidateKey, reverse: false, token);
                return CryptographicOperations.FixedTimeEquals(check[..16], user.AsSpan(0, 16));
            }
        }

        private static uint PermissionBits(PdfValue value)
        {
            double bits = value.Numeric();
            if (bits != Math.Truncate(bits) || bits is < int.MinValue or > uint.MaxValue)
            { throw new InvalidDataException("Invalid PDF Standard permissions."); }
            return unchecked((uint)(long)bits);
        }

        private static void Rc4Rounds(Span<byte> data, ReadOnlySpan<byte> key, bool reverse, CancellationToken token)
        {
            Span<byte> roundKey = stackalloc byte[key.Length];
            for (int round = 0; round < 20; round++)
            {
                int mask = reverse ? 19 - round : round;
                for (int i = 0; i < key.Length; i++) { roundKey[i] = (byte)(key[i] ^ mask); }
                ApplyRc4(data, roundKey, token);
            }
        }

        internal ReadOnlyMemory<byte> DecryptStream(PdfObject obj, PdfValue explicitFilter, CancellationToken token)
        {
            string type = obj.Value.Get("Type").Text;
            if (!encryptMetadata && type == "Metadata") { return obj.Stream; }
            PdfValue name = type == "EmbeddedFile" && dictionary.Get("EFF").Kind != PdfValueKind.Null
                ? dictionary.Get("EFF") : dictionary.Get("StmF");
            PdfCryptMethod method = explicitFilter.Kind == PdfValueKind.Null ? ReadMethod(dictionary, name, version)
                : ReadMethod(dictionary, explicitFilter.Get("Name"), version);
            if (method == PdfCryptMethod.Identity) { return obj.Stream; }
            Span<byte> key = stackalloc byte[32];
            int length = ObjectKey(obj.Number, obj.Generation, method, key);
            if (method != PdfCryptMethod.Rc4) { return DecryptAes(obj.Stream.Span, key[..length], token); }
            byte[] copy = obj.Stream.ToArray();
            ApplyRc4(copy, key[..length], token);
            return copy;
        }

        internal void DecryptStrings(PdfValue value, int number, int generation, CancellationToken token)
        {
            if (_strings == PdfCryptMethod.Identity) { return; }
            Span<byte> key = stackalloc byte[32];
            int length = ObjectKey(number, generation, _strings, key);
            Decrypt(value, key[..length], _strings, token);
        }

        private static void Decrypt(PdfValue value, ReadOnlySpan<byte> key, PdfCryptMethod method, CancellationToken token)
        {
            switch (value.Kind)
            {
                case PdfValueKind.String:
                    if (method == PdfCryptMethod.Rc4) { ApplyRc4(value.Bytes, key, token); }
                    else if (value.Bytes.Length != 0) { value.Bytes = DecryptAes(value.Bytes, key, token).ToArray(); }
                    break;
                case PdfValueKind.Array:
                    foreach (PdfValue child in value.Items) { Decrypt(child, key, method, token); }
                    break;
                case PdfValueKind.Dictionary:
                    foreach (PdfValue child in value.Entries.Values) { Decrypt(child, key, method, token); }
                    break;
            }
        }

        private int ObjectKey(int number, int generation, PdfCryptMethod method, Span<byte> key)
        {
            if (method == PdfCryptMethod.Aes256) { fileKey.CopyTo(key); return fileKey.Length; }
            int suffix = fileKey.Length;
            Span<byte> input = stackalloc byte[suffix + 5 + (method == PdfCryptMethod.Aes128 ? 4 : 0)], digest = stackalloc byte[16];
            fileKey.CopyTo(input);
            input[suffix] = (byte)number;
            input[suffix + 1] = (byte)(number >> 8);
            input[suffix + 2] = (byte)(number >> 16);
            BinaryPrimitives.WriteUInt16LittleEndian(input[(suffix + 3)..], (ushort)generation);
            if (method == PdfCryptMethod.Aes128) { "sAlT"u8.CopyTo(input[(suffix + 5)..]); }
            MD5.HashData(input, digest);
            int length = Math.Min(fileKey.Length + 5, digest.Length);
            digest[..length].CopyTo(key);
            return length;
        }

        private static void ApplyRc4(Span<byte> data, ReadOnlySpan<byte> key, CancellationToken token)
        {
            Span<byte> state = stackalloc byte[256];
            for (int i = 0; i < state.Length; i++) { state[i] = (byte)i; }
            int j = 0;
            for (int i = 0; i < state.Length; i++)
            {
                j = (j + state[i] + key[i % key.Length]) & 255;
                (state[i], state[j]) = (state[j], state[i]);
            }
            int index = 0;
            j = 0;
            for (int offset = 0; offset < data.Length; offset++)
            {
                if ((offset & 4095) == 0) { token.ThrowIfCancellationRequested(); }
                index = (index + 1) & 255;
                j = (j + state[index]) & 255;
                (state[index], state[j]) = (state[j], state[index]);
                data[offset] ^= state[(state[index] + state[j]) & 255];
            }
        }
    }
}
