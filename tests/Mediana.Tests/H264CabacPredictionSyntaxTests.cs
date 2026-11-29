// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264CabacPredictionSyntaxTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public async Task PredictiveBinarizationsMatchIndependentExactIntervals(int initialization) =>
            await H264CabacPredictionTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "H264"),
                Path.Combine(AppContext.BaseDirectory, "Data", "Mp4"), initialization);

        [Theory]
        [InlineData(0, false, 75, 80)]
        [InlineData(2, true, 73, 78)]
        public async Task CodedPatternUsesTheCorrectContextsForCodedPcmAndUnavailableNeighbours(
            int firstMacroblock, bool pcmLeft, int topRightContext, int chromaContext)
        {
            string data = Path.Combine(AppContext.BaseDirectory, "Data");
            H264SliceHeader header = await H264CabacPredictionTestInput.ReadHeaderAsync(Path.Combine(data, "Mp4"));
            header = header with
            {
                Sequence = header.Sequence with { WidthInMbs = 3, HeightInMapUnits = 2, Width = 48, Height = 32 }
            };
            byte[] states = await File.ReadAllBytesAsync(Path.Combine(data, "H264", "cabac-predictive-contexts.bin"));
            H264CabacIntervalWriter writer = H264CabacPredictionTestInput.CreateWriter(states, header);
            writer.Decision(true, 73, 0, 0);
            writer.Decision(false, topRightContext, 0, 0);
            writer.Decision(true, 73, 0, 0);
            writer.Decision(false, 75, 0, 0);
            writer.Decision(true, chromaContext, 0, 0);
            writer.Decision(true, 82, 0, 0);
            writer.Termination(true);

            MediaBufferAllocator allocator = new(1024 * 1024);
            using H264Picture target = new(header.Sequence, allocator, H264SliceKind.P);
            using H264CabacMacroblockState state = new(target, allocator, firstMacroblock);
            state.Types[3] = pcmLeft ? (byte)25 : H264CabacMacroblockState.Inter;
            state.Patterns[3] = pcmLeft ? (byte)0 : (byte)43;
            state.Types[1] = H264CabacMacroblockState.Inter;
            state.Patterns[1] = 20;
            H264BitReader bits = new(writer.ToEbsp());
            H264CabacReader reader = new(ref bits, header);
            H264CabacPictureSyntax syntax = new(reader, target, state);
            Assert.Equal(37, syntax.ReadPattern(ref bits, address: 4, type: 0));
            Assert.Equal(37, state.Patterns[4]);
            Assert.True(reader.Termination(ref bits));
        }

        [Theory]
        [InlineData(32768)]
        [InlineData(-32769)]
        [InlineData(65536)]
        public async Task RejectsMotionDifferencesBeyondSupportedPrecision(int value)
        {
            H264SliceHeader header = await H264CabacPredictionTestInput.ReadHeaderAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp4"));
            byte[] states = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "H264", "cabac-predictive-contexts.bin"));
            H264CabacIntervalWriter writer = H264CabacPredictionTestInput.CreateWriter(states, header);
            H264CabacPredictionTestInput.WriteMotion(writer, value, false, 0);
            writer.Termination(true);
            byte[] bytes = writer.ToEbsp();
            Assert.Throws<InvalidDataException>(() => ReadMotion(bytes, header));
        }

        [Fact]
        public async Task RejectsAReferenceOutsideTheActiveList()
        {
            H264SliceHeader header = await H264CabacPredictionTestInput.ReadHeaderAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp4"));
            byte[] states = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "H264", "cabac-predictive-contexts.bin"));
            H264CabacIntervalWriter writer = H264CabacPredictionTestInput.CreateWriter(states, header);
            writer.Decision(true, 54, 0, 0);
            writer.Decision(true, 58, 0, 0);
            writer.Decision(false, 59, 0, 0);
            writer.Termination(true);
            byte[] bytes = writer.ToEbsp();
            Assert.Throws<InvalidDataException>(() => ReadReference(bytes, header));
        }

        private static int ReadMotion(byte[] bytes, H264SliceHeader header)
        {
            H264BitReader bits = new(bytes);
            H264CabacReader reader = new(ref bits, header);
            return H264CabacMacroblockSyntax.ReadMotionDifference(ref bits, reader, false, 0);
        }

        private static int ReadReference(byte[] bytes, H264SliceHeader header)
        {
            H264BitReader bits = new(bytes);
            H264CabacReader reader = new(ref bits, header);
            return H264CabacMacroblockSyntax.ReadReference(ref bits, reader, 0, 1);
        }
    }
}
