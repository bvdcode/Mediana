// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Tests;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcCabacTests
    {
        [Fact]
        public void AllInitializationTypesDecodeIndependentBinsAndWavefrontSnapshots()
        {
            Assert.True(HevcCabacTestInput.Verify(Path.Combine(AppContext.BaseDirectory, "Data")) > 100000);
        }

        [Fact]
        public void AlignedBypassPreservesLookaheadAndDoesNotConsumeAnAlignmentByte()
        {
            BitReader bits = new(new ArraySegment<byte>([0x52, 0xbe, 0x71]));
            CabacDecoder decoder = new(bits);

            decoder.AlignBypass();

            Assert.Equal(256, decoder.Range);
            Assert.Equal(165, decoder.Offset);
            Assert.Equal(9ul, bits.GetBitPosition());
            Assert.Equal(165u, decoder.ReadBypassBits(8));
            Assert.Equal(124, decoder.Offset);
            Assert.Equal(17ul, bits.GetBitPosition());
        }

        [Fact]
        public void EntropyLoopDoesNotAllocateWorkingStorage()
        {
            string root = Path.Combine(AppContext.BaseDirectory, "Data");
            HevcCabacTestInput.Verify(root);
            Assert.True(HevcCabacTestInput.Verify(root, true) > 100000);
        }

        [Fact]
        public void ContextIndicesCannotCrossIntoAnotherSyntaxGroup()
        {
            HevcCabacReader reader = new(new(new ArraySegment<byte>(new byte[4])), 26);
            Assert.Throws<IndexOutOfRangeException>(() => reader.Read(CabacElement.SplitCodingUnit, 3));
            Assert.Throws<IndexOutOfRangeException>(() => reader.Read(CabacElement.Skip));
            Assert.Throws<ArgumentOutOfRangeException>(() => new HevcCabacReader(new(new ArraySegment<byte>(new byte[4])), 26, 3));
        }

        [Fact]
        public void WavefrontRestoresRiceStatisticsAndTilesResetThem()
        {
            ArraySegment<byte> bytes = new(new byte[4]);
            HevcCabacReader first = new(new(bytes), 26);
            for (int i = 0; i < 4; i++) { first.UpdateRiceStatistic(2, 3); }
            first.StoreWavefrontContexts();
            first.UpdateRiceStatistic(2, 0);
            Assert.Equal(0, first.InitialRiceParameter(2));

            HevcCabacReader next = new(new(bytes), 26);
            next.CopyWavefrontContexts(first);
            Assert.Equal(1, next.InitialRiceParameter(2));
            Assert.Equal(0, next.InitialRiceParameter(3));

            first.StartWavefrontRow(new(bytes), 26);
            Assert.Equal(1, first.InitialRiceParameter(2));
            first.StartTile(new(bytes), 26);
            Assert.Equal(0, first.InitialRiceParameter(2));
            first.StartWavefrontRow(new(bytes), 26);
            Assert.Equal(0, first.InitialRiceParameter(2));
        }

        [Fact]
        public void PcmConsumesAlignedSamplesBeforeRestartingTheArithmeticEngine()
        {
            BitReader bits = new(new ArraySegment<byte>([0xfe, 0x80, 0x37, 0xfe, 0x80]));
            CabacDecoder decoder = new(bits);

            Assert.True(decoder.ReadTermination());
            Assert.Equal(0x37, decoder.BeginPcm().Read(8));
            decoder.RestartAfterPcm();

            Assert.Equal(510, decoder.Range);
            Assert.Equal(509, decoder.Offset);
            Assert.True(decoder.ReadTermination());
        }

        [Fact]
        public void PcmRejectsNonzeroAlignmentBits()
        {
            BitReader bits = new(new ArraySegment<byte>([0xfe, 0x81]));
            CabacDecoder decoder = new(bits);

            Assert.True(decoder.ReadTermination());
            Assert.Throws<InvalidDataException>(() => decoder.BeginPcm());
        }
    }
}
