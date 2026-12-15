// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    /// <summary>Per-media MIKEY direct transport of an SRTP traffic key inside authenticated TLS.</summary>
    internal static class RtspMikey
    {
        private const int KeyBytes = 16;
        private const int MaterialBytes = KeyBytes + 14;
        private const byte KeyPayload = 1;
        private const byte TimestampPayload = 5;
        private const byte PolicyPayload = 10;
        private const byte RandomPayload = 11;
        private const int CommonHeaderBytes = 10;
        private const int MappingBytes = 9;
        private const int RandomBytes = 16;
        private const int KeyDataBytes = 4 + MaterialBytes;

        // RFC 3830 §6.10.1, each one-byte value follows its parameter type and length.
        private static ReadOnlySpan<byte> Policy =>
        [
            0, 1, 1, 1, 1, KeyBytes, 2, 1, 1, 3, 1, 20,
            7, 1, 1, 8, 1, 1, 10, 1, 1, 11, 1, 10
        ];

        public static string CreateRequest(uint source, Uri address, out SrtpSender sender)
        {
            int length = CommonHeaderBytes + MappingBytes + 10 + 2 + RandomBytes + 5 + Policy.Length + 5 + KeyDataBytes;
            Span<byte> message = stackalloc byte[length];
            message.Clear();
            message[0] = 1;
            message[2] = TimestampPayload;
            RandomNumberGenerator.Fill(message.Slice(4, 4));
            message[8] = 1;
            BinaryPrimitives.WriteUInt32BigEndian(message[11..], source);
            Span<byte> time = message[(CommonHeaderBytes + MappingBytes)..];
            time[0] = RandomPayload;
            long ticks = DateTime.UtcNow.Ticks - new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
            ulong ntp = (ulong)(((Int128)ticks << 32) / TimeSpan.TicksPerSecond);
            BinaryPrimitives.WriteUInt64BigEndian(time[2..], ntp);
            Span<byte> random = time[10..];
            random[0] = PolicyPayload;
            random[1] = RandomBytes;
            RandomNumberGenerator.Fill(random.Slice(2, RandomBytes));
            Span<byte> policy = random[(2 + RandomBytes)..];
            policy[0] = KeyPayload;
            BinaryPrimitives.WriteUInt16BigEndian(policy[3..], (ushort)Policy.Length);
            Policy.CopyTo(policy[5..]);
            Span<byte> key = policy[(5 + Policy.Length)..];
            BinaryPrimitives.WriteUInt16BigEndian(key[2..], KeyDataBytes);
            key[5] = 0x20;
            BinaryPrimitives.WriteUInt16BigEndian(key[6..], MaterialBytes);
            Span<byte> material = key.Slice(8, MaterialBytes);
            try
            {
                RandomNumberGenerator.Fill(material);
                string header = $"KeyMgmt: prot=mikey;uri=\"{address.AbsoluteUri}\";data=\"{Convert.ToBase64String(message)}\"\r\n";
                sender = new(source, material[..KeyBytes], material[KeyBytes..]);
                return header;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(message);
            }
        }

        public static SrtpReceiver ReadResponse(Uri address, string? header, string? offer)
        {
            if (header is not null)
            {
                ReadOnlySpan<char> text = header;
                Dictionary<string, string> values = RtspHeaderParameters.Read(ref text, ';');
                if (!text.IsEmpty || !string.Equals(values.GetValueOrDefault("prot"), "mikey", StringComparison.OrdinalIgnoreCase) ||
                    !values.TryGetValue("data", out string? encoded) ||
                    values.TryGetValue("uri", out string? url) && url != address.AbsoluteUri)
                {
                    throw new InvalidDataException("The RTSP KeyMgmt response does not describe this track.");
                }
                return Decode(encoded);
            }
            if (offer is null)
            {
                throw new InvalidDataException("The secure RTSP track has no MIKEY key material.");
            }
            return Decode(offer);
        }

        private static SrtpReceiver Decode(string text)
        {
            byte[] data = new byte[Base64.GetMaxDecodedFromUtf8Length(text.Length)];
            try
            {
                if (!Convert.TryFromBase64String(text, data, out int length))
                {
                    throw new InvalidDataException("Invalid base64 in the RTSP MIKEY message.");
                }
                return Parse(data.AsSpan(0, length));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(data);
            }
        }

        private static SrtpReceiver Parse(ReadOnlySpan<byte> data)
        {
            ReadOnlySpan<byte> header = Take(ref data, CommonHeaderBytes);
            if (header[0] != 1 || header[1] != 0 || header[3] != 0 || header[8] != 1 || header[9] != 0)
            {
                throw new NotSupportedException("RTSPS requires a MIKEY direct key for one SRTP source per track.");
            }
            ReadOnlySpan<byte> mapping = Take(ref data, MappingBytes);
            byte type = header[2];
            bool timestamp = false;
            bool random = false;
            bool policy = false;
            scoped ReadOnlySpan<byte> key = default;
            while (type != 0)
            {
                byte next = Take(ref data, 1)[0];
                switch (type)
                {
                    case TimestampPayload when !timestamp:
                        if (Take(ref data, 9)[0] != 0)
                        {
                            throw new NotSupportedException("The MIKEY timestamp must use NTP.");
                        }
                        timestamp = true;
                        break;
                    case RandomPayload when !random:
                        int bytes = Take(ref data, 1)[0];
                        if (Take(ref data, bytes).Length < RandomBytes)
                        {
                            throw new InvalidDataException("The MIKEY random value is too short.");
                        }
                        random = true;
                        break;
                    case PolicyPayload when !policy:
                        ReadOnlySpan<byte> description = Take(ref data, 4);
                        if (description[0] != mapping[0] || description[1] != 0)
                        {
                            throw new InvalidDataException("The MIKEY policy does not match the SRTP source.");
                        }
                        ValidatePolicy(Take(ref data, BinaryPrimitives.ReadUInt16BigEndian(description[2..])));
                        policy = true;
                        break;
                    case KeyPayload when key.IsEmpty:
                        key = ReadKey(ref data);
                        break;
                    default:
                        throw new NotSupportedException("Unsupported or duplicate MIKEY payload.");
                }
                type = next;
            }
            if (!data.IsEmpty || !policy || !random || !timestamp || key.IsEmpty)
            {
                throw new InvalidDataException("Inconsistent MIKEY payload chain.");
            }
            return new(BinaryPrimitives.ReadUInt32BigEndian(mapping[1..]), key[..KeyBytes], key[KeyBytes..],
                BinaryPrimitives.ReadUInt32BigEndian(mapping[5..]));
        }

        private static ReadOnlySpan<byte> ReadKey(scoped ref ReadOnlySpan<byte> data)
        {
            ReadOnlySpan<byte> header = Take(ref data, 3);
            if (header[0] != 0 || BinaryPrimitives.ReadUInt16BigEndian(header[1..]) != KeyDataBytes)
            {
                throw new NotSupportedException("Expected a single TLS-protected MIKEY traffic key.");
            }
            ReadOnlySpan<byte> key = Take(ref data, KeyDataBytes);
            if (key[0] != 0 || key[1] != 0x20 || BinaryPrimitives.ReadUInt16BigEndian(key[2..]) != MaterialBytes ||
                Take(ref data, 1)[0] != 0)
            {
                throw new NotSupportedException("Unsupported MIKEY key format or authentication type.");
            }
            return key[4..];
        }

        private static void ValidatePolicy(ReadOnlySpan<byte> data)
        {
            int found = 0;
            while (!data.IsEmpty)
            {
                ReadOnlySpan<byte> field = Take(ref data, 3);
                int i = 0;
                while (i < Policy.Length && Policy[i] != field[0])
                {
                    i += 3;
                }
                if (i == Policy.Length || !Policy.Slice(i, 3).SequenceEqual(field) || (found & (1 << (i / 3))) != 0)
                {
                    throw new NotSupportedException("RTSPS requires the AES_CM_128_HMAC_SHA1_80 profile.");
                }
                found |= 1 << (i / 3);
            }
            if (found != (1 << (Policy.Length / 3)) - 1)
            {
                throw new InvalidDataException("Incomplete MIKEY SRTP policy.");
            }
        }

        private static ReadOnlySpan<byte> Take(scoped ref ReadOnlySpan<byte> data, int count)
        {
            if (data.Length < count)
            {
                throw new InvalidDataException("Truncated MIKEY message.");
            }
            ReadOnlySpan<byte> field = data[..count];
            data = data[count..];
            return field;
        }
    }
}
