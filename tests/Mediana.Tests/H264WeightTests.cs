// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using System.Runtime.InteropServices;

namespace Mediana.Tests
{
    public class H264WeightTests
    {
        [Fact]
        public void ReadsDefaultWeightsAndExplicitSignedWeights()
        {
            // Denominators 0/0, identity reference, then luma -1/+2 and Cb +2/-1, Cr 0/+1.
            H264BitReader bits = new(H264TestBits.Rbsp("1 1 00 1 011 00100 1 00100 011 1 010"));
            (H264WeightTable? table, _) = H264WeightTable.Read(ref bits, 2, 0);
            Assert.NotNull(table);
            bits.ReadTrailingBits();
            Assert.Equal(new H264PredictionWeight(1, 0, 1, 0, 1, 0), table.Entries[0]);
            Assert.Equal(new H264PredictionWeight(-1, 2, 2, -1, 0, 1), table.Entries[1]);
            byte[] samples = [0, 1, 2, 255];
            table.Apply(1, 0, samples);
            Assert.Equal(new byte[] { 2, 1, 0, 0 }, samples);
            samples = [0, 1, 128, 255];
            table.Apply(1, 1, samples);
            Assert.Equal(new byte[] { 0, 1, 255, 255 }, samples);
            table.Apply(1, 2, samples);
            Assert.All(samples, value => Assert.Equal(1, value));
        }

        [Fact]
        public void ListOneReadsExplicitSignedWeightsWithTheSameDenominators()
        {
            H264BitReader bits = new(H264TestBits.Rbsp("010 011 00 1 011 00100 1 00100 011 1 010"));
            (H264WeightTable? l0, H264WeightTable? l1) = H264WeightTable.Read(ref bits, 1, 1);
            Assert.NotNull(l0);
            bits.ReadTrailingBits();
            Assert.Equal(new[] { new H264PredictionWeight(2, 0, 4, 0, 4, 0) }, l0.Entries);
            Assert.NotNull(l1);
            Assert.Equal(1, l1.LumaDenominator);
            Assert.Equal(2, l1.ChromaDenominator);
            Assert.Equal(new[] { new H264PredictionWeight(-1, 2, 2, -1, 0, 1) }, l1.Entries);
        }

        [Fact]
        public void MonochromeWeightsReadOnlyLumaSyntax()
        {
            H264BitReader bits = new(H264TestBits.Rbsp("010 0 1 011 00100"));
            (H264WeightTable? l0, H264WeightTable? l1) = H264WeightTable.Read(ref bits, 1, 1, hasChroma: false);
            Assert.NotNull(l0);
            bits.ReadTrailingBits();
            Assert.Equal(1, l0.LumaDenominator);
            Assert.Equal(0, l0.ChromaDenominator);
            Assert.Equal(new H264PredictionWeight(2, 0, 1, 0, 1, 0), Assert.Single(l0.Entries));
            Assert.NotNull(l1);
            Assert.Equal(new H264PredictionWeight(-1, 2, 1, 0, 1, 0), Assert.Single(l1.Entries));
        }

        [Fact]
        public void TruncatedListOneWeightIsRejected()
        {
            byte[] payload = H264TestBits.Rbsp("1 1 00 1" + new string('0', 40), trailing: false);
            Assert.Throws<InvalidDataException>(() => ReadWeights(payload, retain: true));
            Assert.Throws<InvalidDataException>(() => ReadWeights(payload, retain: false));
        }

        private static void ReadWeights(byte[] payload, bool retain)
        {
            H264BitReader bits = new(payload);
            H264WeightTable.Read(ref bits, 1, 1, retain: retain);
        }

        [Fact]
        public void WeightsRoundBeforeOffsetAndClipAfterwards()
        {
            H264WeightTable table = new(1, 1, [new H264PredictionWeight(1, -1, -1, 128, 127, 127)]);
            byte[] samples = [0, 1, 2, 3, 254, 255];
            table.Apply(0, 0, samples);
            Assert.Equal(new byte[] { 0, 0, 0, 1, 126, 127 }, samples);
            samples = [0, 1, 2, 3, 254, 255];
            table.Apply(0, 1, samples);
            Assert.Equal(new byte[] { 128, 128, 127, 127, 1, 1 }, samples);
        }

        [Theory]
        [InlineData(9)]
        [InlineData(10)]
        [InlineData(12)]
        [InlineData(14)]
        public void IdentityWeightsPreserveWideSamplesPerPlane(int bitDepth)
        {
            int maximum = (1 << bitDepth) - 1;
            H264WeightTable table = new(7, 3, [new H264PredictionWeight(128, 0, 8, 1, 8, 0)]);
            ushort[] original = [0, 1, 255, 256, (ushort)(maximum - 1), (ushort)maximum];
            ushort[] samples = (ushort[])original.Clone();
            Span<byte> bytes = MemoryMarshal.AsBytes(samples.AsSpan());
            table.Apply(0, 0, bytes, bitDepth);
            Assert.Equal(original, samples);
            table.Apply(0, 2, bytes, bitDepth);
            Assert.Equal(original, samples);
            table.Apply(0, 1, bytes, bitDepth);
            for (int i = 0; i < samples.Length; i++)
            {
                Assert.Equal(Math.Min(original[i] + (1 << (bitDepth - 8)), maximum), samples[i]);
            }
        }

        [Fact]
        public void DefaultDenominatorSevenStillPreservesEightBitSamples()
        {
            H264BitReader bits = new(H264TestBits.Rbsp("0001000 0001000 00"));
            (H264WeightTable? table, _) = H264WeightTable.Read(ref bits, 1, 0);
            Assert.NotNull(table);
            byte[] samples = [0, 1, 127, 128, 255];
            table.Apply(0, 0, samples);
            Assert.Equal(new byte[] { 0, 1, 127, 128, 255 }, samples);
        }
    }
}
