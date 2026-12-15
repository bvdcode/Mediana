// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;

namespace Mediana.Tests
{
    public class H264CabacDecoderTests
    {
        [Fact]
        public void PackedDecisionsMatchEveryNormalizedRangeAndBothTransitions()
        {
            for (int packed = 0; packed < 128; packed++)
            {
                H264CabacContext context = new((byte)packed);
                ulong decision = H264CabacDecisionTable.Read(packed);
                Assert.Equal(context.NextMostProbable().Packed, H264CabacDecisionTable.Next(decision, 0).Packed);
                Assert.Equal(context.NextLeastProbable().Packed, H264CabacDecisionTable.Next(decision, -1).Packed);
                for (int range = 256; range <= 510; range++)
                {
                    int width = H264CabacTables.LpsRange(context.State, range);
                    Assert.Equal(width, H264CabacDecisionTable.LeastRange(decision, range));
                    int shift = 0;
                    while ((width << shift) < 256)
                    {
                        shift++;
                    }
                    Assert.Equal(shift, H264CabacDecisionTable.LeastShift(decision, range));
                }
            }
        }

        [Theory]
        [InlineData(4)]
        [InlineData(16)]
        public void IntraModeGroupsPreserveDecisionOrderAndArithmeticState(int count)
        {
            byte[] input = new byte[8192];
            new Random(1988).NextBytes(input);
            input[0] = 0x55;
            H264BitReader bits = new(input);
            H264BitReader referenceBits = new(input);
            H264CabacDecoder decoder = new(ref bits);
            H264CabacDecoder reference = new(ref referenceBits);
            H264CabacContext predicted = new(7, true);
            H264CabacContext remaining = new(0, false);
            H264CabacContext referencePredicted = predicted;
            H264CabacContext referenceRemaining = remaining;
            Span<H264IntraModeCode> modes = stackalloc H264IntraModeCode[count];
            int predictions = 0;
            int literals = 0;
            for (int group = 0; group < 128; group++)
            {
                decoder.ReadIntraModes(ref bits, ref predicted, ref remaining, modes);
                foreach (H264IntraModeCode code in modes)
                {
                    bool usePrediction = reference.ReadBin(ref referenceBits, ref referencePredicted);
                    int remainder = 0;
                    if (usePrediction)
                    {
                        predictions++;
                    }
                    else
                    {
                        literals++;
                        for (int bit = 0; bit < 3; bit++)
                        {
                            if (reference.ReadBin(ref referenceBits, ref referenceRemaining))
                            {
                                remainder |= 1 << bit;
                            }
                        }
                    }
                    for (int candidate = 0; candidate <= 8; candidate++)
                    {
                        int literal = remainder + (remainder >= candidate ? 1 : 0);
                        Assert.Equal(usePrediction ? candidate : literal, code.Resolve(candidate));
                    }
                }
                Assert.Equal(reference.Range, decoder.Range);
                Assert.Equal(reference.Offset, decoder.Offset);
                Assert.Equal(reference.GetBitPosition(ref referenceBits), decoder.GetBitPosition(ref bits));
                Assert.Equal(referencePredicted.Packed, predicted.Packed);
                Assert.Equal(referenceRemaining.Packed, remaining.Packed);
            }
            Assert.True(predictions > 0);
            Assert.True(literals > 0);
        }

        [Fact]
        public void MixedBinsMatchTheExactIntervalWriter() => H264CabacTestInput.VerifyMixedBins();

        [Fact]
        public void EveryOffsetAtRepresentativeRangesMatchesNormativeDecisionTables() =>
            Assert.Equal(245504, H264CabacDecisionTestInput.Verify());

        [Fact]
        public void MostProbableDecisionAdvancesStateWithoutRenormalizing()
        {
            H264BitReader reader = new([0, 0]);
            H264CabacDecoder decoder = new(ref reader);
            H264CabacContext context = new(0, false);
            Assert.False(decoder.ReadBin(ref reader, ref context));
            Assert.Equal(1, context.State);
            Assert.Equal(270, decoder.Range);
            Assert.Equal(0, decoder.Offset);
        }

        [Fact]
        public void LeastProbableDecisionAtStateZeroFlipsTheSymbolAndRenormalizes()
        {
            H264BitReader reader = new([0xfe, 0x80]);
            H264CabacDecoder decoder = new(ref reader);
            H264CabacContext context = new(0, false);
            Assert.True(decoder.ReadBin(ref reader, ref context));
            Assert.Equal(0, context.State);
            Assert.True(context.MostProbableSymbol);
            Assert.Equal(480, decoder.Range);
            Assert.Equal(478, decoder.Offset);
        }

        [Fact]
        public void BypassPreservesTheRange()
        {
            H264BitReader reader = new([0x96, 0]);
            H264CabacDecoder decoder = new(ref reader);
            Assert.True(decoder.ReadBypass(ref reader));
            Assert.Equal(510, decoder.Range);
            Assert.Equal(90, decoder.Offset);
        }

        [Fact]
        public void FalseTerminationAllowsAnotherDecision()
        {
            H264BitReader reader = new([0, 0]);
            H264CabacDecoder decoder = new(ref reader);
            Assert.False(decoder.ReadTermination(ref reader));
            Assert.Equal(508, decoder.Range);
            H264CabacContext context = new(0, true);
            Assert.True(decoder.ReadBin(ref reader, ref context));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void TrueTerminationRejectsEveryFurtherRead(int operation) =>
            Assert.Throws<InvalidOperationException>(() => ReadAfterTermination(operation));

        [Theory]
        [InlineData(new byte[] { })]
        [InlineData(new byte[] { 0 })]
        [InlineData(new byte[] { 255, 0 })]
        [InlineData(new byte[] { 255, 128 })]
        public void RejectsTruncationAndForbiddenInitialOffsets(byte[] payload) =>
            Assert.Throws<InvalidDataException>(() => Initialize(payload));

        [Fact]
        public void RejectsAnUnalignedStart() =>
            Assert.Throws<InvalidDataException>(() => Initialize([0, 0], 1));

        [Fact]
        public void RejectsExhaustedRenormalization() =>
            Assert.Throws<InvalidDataException>(ReadPastEnd);

        [Theory]
        [InlineData(-1)]
        [InlineData(33)]
        [InlineData(int.MaxValue)]
        public void RejectsInvalidBypassWidths(int count) =>
            Assert.Throws<ArgumentOutOfRangeException>(() => ReadBypassWidth(count));

        [Fact]
        public void ReadsThroughH264EmulationPreventionWithoutReplacingTheReader()
        {
            H264BitReader reader = new([0, 0, 3, 0, 0, 3, 0]);
            H264CabacDecoder decoder = new(ref reader);
            for (int index = 0; index < 31; index++)
            {
                Assert.False(decoder.ReadBypass(ref reader));
            }
            Assert.Equal(40, decoder.GetBitPosition(ref reader));
            Assert.Equal(510, decoder.Range);
            Assert.Equal(0, decoder.Offset);
        }

        [Fact]
        public void TerminationReturnsLookaheadBeforePcmAndRestart()
        {
            H264BitReader reader = new([0x7f, 0x40, 0xde, 0xad, 0x12, 0x34]);
            H264CabacDecoder decoder = new(ref reader);
            Assert.False(decoder.ReadBypass(ref reader));
            Assert.Equal(10, decoder.GetBitPosition(ref reader));
            Assert.True(decoder.ReadTermination(ref reader));
            Assert.Equal(10, reader.BitPosition);
            reader.AlignZero();
            Assert.Equal(0xdeadU, reader.ReadBits(16));
            H264CabacDecoder next = new(ref reader);
            Assert.Equal(36, next.Offset);
            Assert.Equal(41, next.GetBitPosition(ref reader));
        }

        private static void Initialize(byte[] payload, int prefixBits = 0)
        {
            H264BitReader reader = new(payload);
            reader.ReadBits(prefixBits);
            _ = new H264CabacDecoder(ref reader);
        }

        private static void ReadAfterTermination(int operation)
        {
            H264BitReader reader = new([0xfe, 0x80]);
            H264CabacDecoder decoder = new(ref reader);
            Assert.True(decoder.ReadTermination(ref reader));
            Assert.Equal(508, decoder.Range);
            H264CabacContext context = new(0, false);
            switch (operation)
            {
                case 0:
                    decoder.ReadBin(ref reader, ref context);
                    break;
                case 1:
                    decoder.ReadBypass(ref reader);
                    break;
                case 2:
                    decoder.ReadBypassBits(ref reader, 0);
                    break;
                case 3:
                    decoder.ReadTermination(ref reader);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }
        }

        private static void ReadPastEnd()
        {
            H264BitReader reader = new([254, 255]);
            H264CabacDecoder decoder = new(ref reader);
            H264CabacContext context = new(63, false);
            Assert.True(decoder.ReadBin(ref reader, ref context));
            Assert.Equal(16, decoder.GetBitPosition(ref reader));
            decoder.ReadBin(ref reader, ref context);
        }

        private static void ReadBypassWidth(int count)
        {
            H264BitReader reader = new([0, 0]);
            H264CabacDecoder decoder = new(ref reader);
            decoder.ReadBypassBits(ref reader, count);
        }
    }
}
