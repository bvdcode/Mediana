// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Formats.Audio;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class Pcm16Tests
    {
        [Fact]
        public void BothByteOrdersPreserveEverySignedValueAndOutputBounds()
        {
            short[] samples = new short[65536];
            for (int index = 0; index < samples.Length; index++)
            {
                samples[index] = (short)(short.MinValue + index);
            }
            byte[] encoded = new byte[samples.Length * 2 + 2];
            short[] decoded = new short[samples.Length + 1];
            encoded[0] = 17;
            encoded[^1] = 71;
            decoded[^1] = 42;
            Pcm16.WriteBigEndian(samples, encoded.AsSpan(1));
            for (int index = 0; index < samples.Length; index++)
            {
                Assert.Equal(samples[index], BinaryPrimitives.ReadInt16BigEndian(encoded.AsSpan(1 + index * 2)));
            }
            Pcm16.ReadBigEndian(encoded.AsSpan(1, samples.Length * 2), decoded);
            Assert.True(samples.AsSpan().SequenceEqual(decoded.AsSpan(0, samples.Length)));
            decoded.AsSpan(0, samples.Length).Clear();
            Pcm16.WriteLittleEndian(samples, encoded.AsSpan(1));
            for (int index = 0; index < samples.Length; index++)
            {
                Assert.Equal(samples[index], BinaryPrimitives.ReadInt16LittleEndian(encoded.AsSpan(1 + index * 2)));
            }
            Pcm16.ReadLittleEndian(encoded.AsSpan(1, samples.Length * 2), decoded);
            Assert.True(samples.AsSpan().SequenceEqual(decoded.AsSpan(0, samples.Length)));
            Assert.Equal(17, encoded[0]);
            Assert.Equal(71, encoded[^1]);
            Assert.Equal(42, decoded[^1]);
        }

        [Fact]
        public void RejectsPartialSamplesAndShortDestinations()
        {
            Assert.Throws<InvalidDataException>(() => Pcm16.ReadBigEndian([1, 2, 3], new short[2]));
            Assert.Throws<InvalidDataException>(() => Pcm16.ReadLittleEndian([1], new short[1]));
            Assert.Throws<ArgumentException>(() => Pcm16.WriteBigEndian([1, 2], new byte[3]));
            Assert.Throws<ArgumentException>(() => Pcm16.ReadLittleEndian([1, 2], []));
        }

        [Fact]
        public void L16SplitsOnlyBetweenCompleteGroupsAndWritesNetworkOrder()
        {
            short[] samples = [short.MinValue, -1, 0, 1, 257, short.MaxValue, -2, 3, 4];
            RtpL16Packetizer sender = new(samples, 3);
            Span<byte> output = stackalloc byte[17];
            output.Fill(0xff);
            Assert.True(sender.TryWritePayload(output, out int written, out int ticks));
            Assert.Equal((12, 2), (written, ticks));
            Assert.Equal("8000FFFF0000000101017FFF", Convert.ToHexString(output[..written]));
            Assert.False(output[written..].ContainsAnyExcept((byte)0xff));
            Assert.True(sender.TryWritePayload(output, out written, out ticks));
            Assert.Equal((6, 1), (written, ticks));
            Assert.Equal("FFFE00030004", Convert.ToHexString(output[..written]));
            Assert.False(sender.TryWritePayload(output, out written, out ticks));
            Assert.Equal((0, 0), (written, ticks));
            Assert.Equal(short.MinValue, samples[0]);
        }

        [Fact]
        public void L16RejectsPartialGroupsAndInsufficientPacketCapacity()
        {
            Assert.Throws<ArgumentException>(() => new RtpL16Packetizer([1, 2, 3], 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RtpL16Packetizer([], 0));
            Assert.Throws<ArgumentException>(() => new RtpL16Packetizer([1, 2], 2)
                .TryWritePayload(new byte[3], out _, out _));
        }
    }
}
