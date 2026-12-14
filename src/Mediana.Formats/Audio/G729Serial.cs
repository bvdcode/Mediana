// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Formats.Audio
{
    /// <summary>The little-endian G.192 word representation of 8 kbps G.729 speech.</summary>
    public static class G729Serial
    {
        private const ushort GoodFrame = 0x6b21;
        private const ushort ErasedFrame = 0x6b20;
        private const ushort ZeroBit = 0x007f;
        private const ushort OneBit = 0x0081;
        private const int SpeechBits = G729Speech.BytesPerFrame * 8;
        private const int HeaderBytes = 2 * sizeof(ushort);
        public const int BytesPerFrame = HeaderBytes + SpeechBits * sizeof(ushort);

        public static bool IsFrame(ReadOnlySpan<byte> source)
        {
            Span<byte> payload = stackalloc byte[G729Speech.BytesPerFrame];
            return TryReadFrame(source, payload, out _);
        }

        public static bool HasSpeechHeader(ReadOnlySpan<byte> source) =>
            source.Length >= HeaderBytes &&
            BinaryPrimitives.ReadUInt16LittleEndian(source) is GoodFrame or ErasedFrame &&
            BinaryPrimitives.ReadUInt16LittleEndian(source[2..]) == SpeechBits;

        /// <summary>Reads a word-serial frame into a network-format payload and reports its erasure status.</summary>
        public static bool TryReadFrame(ReadOnlySpan<byte> source, Span<byte> payload, out bool erased)
        {
            erased = false;
            if (source.Length < BytesPerFrame || payload.Length < G729Speech.BytesPerFrame || !HasSpeechHeader(source))
            {
                return false;
            }
            erased = BinaryPrimitives.ReadUInt16LittleEndian(source) == ErasedFrame;
            for (int i = 0; i < G729Speech.BytesPerFrame; i++)
            {
                int packed = 0;
                int offset = HeaderBytes + i * 8 * sizeof(ushort);
                for (int bit = 0; bit < 8; bit++)
                {
                    ushort code = BinaryPrimitives.ReadUInt16LittleEndian(source[(offset + bit * sizeof(ushort))..]);
                    if (code is not (OneBit or ZeroBit or 0))
                    {
                        return false;
                    }
                    erased |= code == 0;
                    packed = (packed << 1) | (code == OneBit ? 1 : 0);
                }
                payload[i] = (byte)packed;
            }
            return true;
        }

        /// <summary>Writes a complete 8 kbps speech frame in little-endian word-serial format.</summary>
        public static void WriteFrame(ReadOnlySpan<byte> payload, Span<byte> destination)
        {
            if (payload.Length != G729Speech.BytesPerFrame || destination.Length < BytesPerFrame)
            {
                throw new ArgumentException("G.729 serial output requires one complete input frame and one serial record.");
            }
            BinaryPrimitives.WriteUInt16LittleEndian(destination, GoodFrame);
            BinaryPrimitives.WriteUInt16LittleEndian(destination[2..], SpeechBits);
            int offset = HeaderBytes;
            foreach (byte octet in payload)
            {
                for (int bit = 7; bit >= 0; bit--)
                {
                    ushort value = (octet & (1 << bit)) == 0 ? ZeroBit : OneBit;
                    BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], value);
                    offset += sizeof(ushort);
                }
            }
        }
    }
}
