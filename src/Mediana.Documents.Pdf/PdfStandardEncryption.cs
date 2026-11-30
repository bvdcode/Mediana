// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Mediana.Documents.Pdf
{
    internal class PdfStandardEncryption(byte[] fileKey)
    {
        private static ReadOnlySpan<byte> Padding =>
        [
            0x28, 0xbf, 0x4e, 0x5e, 0x4e, 0x75, 0x8a, 0x41, 0x64, 0x00, 0x4e, 0x56, 0xff, 0xfa, 0x01, 0x08,
            0x2e, 0x2e, 0x00, 0xb6, 0xd0, 0x68, 0x3e, 0x80, 0x2f, 0x0c, 0xa9, 0xfe, 0x64, 0x53, 0x69, 0x7a
        ];

        internal static PdfStandardEncryption Open(PdfValue encryption, PdfValue identifiers)
        {
            if (encryption.Get("Filter").Text != "Standard") { throw new NotSupportedException("Unsupported PDF security handler."); }
            int version = encryption.Get("V").Integer(), revision = encryption.Get("R").Integer();
            if (version is not (1 or 2) || revision is not (2 or 3))
            { throw new NotSupportedException("Unsupported PDF Standard encryption version."); }
            int length = version == 1 || encryption.Get("Length").Kind == PdfValueKind.Null ? 40 : encryption.Get("Length").Integer();
            if (length is < 40 or > 128 || length % 8 != 0 || (revision == 2 && length != 40))
            { throw new InvalidDataException("Invalid PDF encryption key length."); }
            length /= 8;
            byte[] owner = encryption.Get("O").Bytes, user = encryption.Get("U").Bytes;
            if (owner.Length != 32 || user.Length != 32 || identifiers.Items.Length == 0 || identifiers.Items[0].Kind != PdfValueKind.String)
            { throw new InvalidDataException("Invalid PDF Standard encryption credentials or file identifier."); }
            byte[] id = identifiers.Items[0].Bytes;
            Span<byte> permissions = stackalloc byte[4], digest = stackalloc byte[16];
            BinaryPrimitives.WriteInt32LittleEndian(permissions, encryption.Get("P").Integer());
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            hash.AppendData(Padding);
            hash.AppendData(owner);
            hash.AppendData(permissions);
            hash.AppendData(id);
            hash.GetHashAndReset(digest);
            if (revision == 3)
            {
                for (int round = 0; round < 50; round++)
                {
                    hash.AppendData(digest[..length]);
                    hash.GetHashAndReset(digest);
                }
            }
            byte[] key = digest[..length].ToArray();
            Span<byte> check = stackalloc byte[32];
            if (revision == 2)
            {
                Padding.CopyTo(check);
                ApplyRc4(check, key, default);
                if (CryptographicOperations.FixedTimeEquals(check, user)) { return new(key); }
            }
            else
            {
                hash.AppendData(Padding);
                hash.AppendData(id);
                hash.GetHashAndReset(check[..16]);
                Span<byte> roundKey = stackalloc byte[length];
                for (int round = 0; round < 20; round++)
                {
                    for (int i = 0; i < length; i++) { roundKey[i] = (byte)(key[i] ^ round); }
                    ApplyRc4(check[..16], roundKey, default);
                }
                if (CryptographicOperations.FixedTimeEquals(check[..16], user.AsSpan(0, 16))) { return new(key); }
            }
            throw new NotSupportedException("The PDF requires a password.");
        }

        internal ReadOnlyMemory<byte> DecryptStream(PdfObject obj, CancellationToken token)
        {
            byte[] stream = obj.Stream.ToArray();
            Span<byte> key = stackalloc byte[Math.Min(fileKey.Length + 5, 16)];
            ObjectKey(obj.Number, obj.Generation, key);
            ApplyRc4(stream, key, token);
            return stream;
        }

        internal void DecryptStrings(PdfValue value, int number, int generation, CancellationToken token)
        {
            Span<byte> key = stackalloc byte[Math.Min(fileKey.Length + 5, 16)];
            ObjectKey(number, generation, key);
            Decrypt(value, key, token);
        }

        private static void Decrypt(PdfValue value, ReadOnlySpan<byte> key, CancellationToken token)
        {
            switch (value.Kind)
            {
                case PdfValueKind.String: ApplyRc4(value.Bytes, key, token); break;
                case PdfValueKind.Array:
                    foreach (PdfValue child in value.Items) { Decrypt(child, key, token); }
                    break;
                case PdfValueKind.Dictionary:
                    foreach (PdfValue child in value.Entries.Values) { Decrypt(child, key, token); }
                    break;
            }
        }

        private void ObjectKey(int number, int generation, Span<byte> key)
        {
            Span<byte> input = stackalloc byte[fileKey.Length + 5], digest = stackalloc byte[16];
            fileKey.CopyTo(input);
            input[^5] = (byte)number;
            input[^4] = (byte)(number >> 8);
            input[^3] = (byte)(number >> 16);
            BinaryPrimitives.WriteUInt16LittleEndian(input[^2..], (ushort)generation);
            MD5.HashData(input, digest);
            digest[..key.Length].CopyTo(key);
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
