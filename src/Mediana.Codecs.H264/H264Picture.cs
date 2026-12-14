// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture : IDisposable
    {
        public const byte InterMode = 9;
        private readonly int motionComponentBytes;
        private int MotionBytesPerBlock => sizeof(byte) + 2 * motionComponentBytes;
        private readonly WritableMediaBuffer storage;
        private readonly int modesOffset;
        private readonly int quantizersOffset;
        private readonly int lumaBlocks;
        private readonly int chromaBlocks;
        private readonly int macroblocks;
        private readonly int referenceLists;
        private readonly bool packedResiduals;
        private readonly H264MacroblockGrid grid;
        private Memory<byte> metadata;
        private Memory<byte> lumaModes;
        private H264ScalingLists? pictureScaling;
        private int scalingPlane;

        public H264Picture(H264SequenceParameterSet sequence, MediaBufferAllocator allocator, H264SliceKind kind,
            H264PictureStructure structure = H264PictureStructure.Frame)
            : this(sequence, allocator, kind, structure, compactMotion: false)
        {
        }

        public static H264Picture CreateForCoding(H264SequenceParameterSet sequence, MediaBufferAllocator allocator,
            H264SliceKind kind, H264PictureStructure structure = H264PictureStructure.Frame, bool packedResiduals = false,
            int alphaBitDepth = 0, Memory<byte> borrowedLuma = default) =>
            new(sequence, allocator, kind, structure, compactMotion: true, packedResiduals,
                alphaBitDepth: alphaBitDepth, borrowedLuma: borrowedLuma);

        internal static H264Picture CreateForBidirectionalEncoding(H264SequenceParameterSet sequence, MediaBufferAllocator allocator) =>
            new(sequence, allocator, H264SliceKind.B, H264PictureStructure.Frame, compactMotion: true, allocatePixels: false);

        private H264Picture(H264SequenceParameterSet sequence, MediaBufferAllocator allocator, H264SliceKind kind,
            H264PictureStructure structure, bool compactMotion, bool packedResiduals = false, bool allocatePixels = true,
            int alphaBitDepth = 0, Memory<byte> borrowedLuma = default)
        {
            this.packedResiduals = packedResiduals;
            referenceLists = kind switch
            {
                H264SliceKind.I or H264SliceKind.P or H264SliceKind.Sp or H264SliceKind.Si => 1,
                H264SliceKind.B => 2,
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            Sequence = sequence;
            Structure = structure;
            Layout = new H264PictureLayout(sequence, structure);
            motionComponentBytes = compactMotion && !Layout.MacroblockAdaptiveFrameField ? sizeof(short) : sizeof(int);
            LumaQuantizer = new H264Quantizer(sequence.LumaBitDepth);
            ChromaQuantizer = new H264Quantizer(sequence.DecodedChromaBitDepth);
            SampleBytes = sequence.LumaBitDepth <= 8 ? 1 : 2;
            MaximumSample = (1 << sequence.LumaBitDepth) - 1;
            AlphaBitDepth = alphaBitDepth;
            Width = sequence.CodedWidth;
            Height = sequence.CodedHeight / (Layout.IsField ? 2 : 1);
            int lumaSamples = checked(Width * Height);
            int lumaBytes = checked(lumaSamples * SampleBytes);
            ChromaVerticalScale = sequence.ChromaFormat switch
            {
                1 => 2,
                0 or 2 or 3 => 1,
                _ => throw new NotSupportedException("The H.264 picture has an unsupported chroma layout.")
            };
            ChromaHorizontalScale = HasSubsampledChroma ? 2 : 1;
            ChromaMacroblockHeight = sequence.ChromaArrayType != 0 ? 16 / ChromaVerticalScale : 0;
            ChromaMacroblockSamples = 16 / ChromaHorizontalScale * ChromaMacroblockHeight;
            MacroblockSamples = 256 + 2 * ChromaMacroblockSamples;
            LumaMacroblockBytes = 256 * SampleBytes;
            ChromaMacroblockBytes = ChromaMacroblockSamples * SampleBytes;
            MacroblockBytes = MacroblockSamples * SampleBytes;
            int chromaBytes = HasChroma ? lumaBytes / (ChromaHorizontalScale * ChromaVerticalScale) : 0;
            if (!borrowedLuma.IsEmpty && (chromaBytes != 0 || borrowedLuma.Length != lumaBytes || alphaBitDepth != 0))
            {
                throw new ArgumentException("Borrowed H.264 luma requires a matching monochrome picture.", nameof(borrowedLuma));
            }
            lumaBlocks = lumaSamples / 16;
            chromaBlocks = chromaBytes / (16 * SampleBytes);
            macroblocks = lumaSamples / 256;
            modesOffset = packedResiduals ? checked(macroblocks * sizeof(uint)) : checked(lumaBlocks + chromaBlocks * 2);
            int metadataBytes = checked(modesOffset + lumaBlocks * (1 + MotionBytesPerBlock * referenceLists) + macroblocks * 2);
            int fieldPairBytes = Layout.MacroblockAdaptiveFrameField ? macroblocks / 2 : 0;
            storage = allocator.Allocate(checked(metadataBytes + fieldPairBytes));
            bool complete = false;
            try
            {
                metadata = storage.Memory;
                lumaModes = metadata.Slice(modesOffset, lumaBlocks);
                quantizersOffset = modesOffset + lumaBlocks * (1 + MotionBytesPerBlock * referenceLists);
                grid = new(Layout, sequence.WidthInMbs, metadata.Slice(metadataBytes, fieldPairBytes));
                if (!borrowedLuma.IsEmpty)
                {
                    lumaPixels = borrowedLuma;
                }
                else if (allocatePixels)
                {
                    int storedChromaBytes = sequence.SeparateColourPlane ? lumaBytes : chromaBytes;
                    int colorBytes = checked(lumaBytes + storedChromaBytes * 2);
                    int alphaBytes = checked(lumaSamples * ((alphaBitDepth + 7) / 8));
                    writablePixels = allocator.Allocate(checked(colorBytes + alphaBytes));
                    Memory<byte> pixels = writablePixels.Memory;
                    lumaPixels = pixels[..lumaBytes];
                    firstChromaPixels = pixels.Slice(lumaBytes, storedChromaBytes);
                    secondChromaPixels = pixels.Slice(lumaBytes + storedChromaBytes, storedChromaBytes);
                    alphaPixels = pixels[colorBytes..];
                }
                complete = true;
            }
            finally
            {
                if (!complete)
                {
                    storage.Dispose();
                }
            }
            Modes.Fill(byte.MaxValue);
            ReferenceIndices(H264ReferenceList.L0).Fill(byte.MaxValue);
            if (referenceLists == 2)
            {
                ReferenceIndices(H264ReferenceList.L1).Fill(byte.MaxValue);
            }
        }

        public H264SequenceParameterSet Sequence { get; }
        internal void SetScaling(H264SliceHeader header)
        {
            pictureScaling = header.Picture.ScalingLists;
            scalingPlane = header.ColourPlaneId;
        }

        internal ReadOnlySpan<byte> Scaling4x4(int plane, bool intra) =>
            H264ScalingLists.Resolve(Sequence.ScalingLists, pictureScaling, (intra ? 0 : 3) + plane + scalingPlane);

        internal ReadOnlySpan<byte> Scaling8x8(int plane, bool intra) =>
            H264ScalingLists.Resolve(Sequence.ScalingLists, pictureScaling, (intra ? 6 : 7) + 2 * (plane + scalingPlane));

        public H264PictureStructure Structure { get; }
        public H264PictureLayout Layout { get; }
        public ref readonly H264MacroblockGrid Grid => ref grid;
        public H264Quantizer LumaQuantizer { get; }
        public H264Quantizer ChromaQuantizer { get; }
        public int Width { get; }
        public int Height { get; }
        public int ChromaVerticalScale { get; }
        public int ChromaHorizontalScale { get; }
        public bool HasChroma => ChromaMacroblockHeight != 0;
        internal int AlphaBitDepth { get; }
        public bool HasSubsampledChroma => Sequence.ChromaFormat is 1 or 2;
        public bool FullResolutionChroma => Sequence.ChromaArrayType == 3;
        public int PlaneCount => HasChroma ? 3 : 1;
        public int HorizontalScale(int plane) => plane == 0 ? 1 : ChromaHorizontalScale;
        public int SampleBytes { get; }
        public int LumaMacroblockBytes { get; }
        public int ChromaMacroblockBytes { get; }
        public int MacroblockBytes { get; }
        public int MaximumSample { get; }
        public int ChromaMacroblockHeight { get; }
        public int ChromaMacroblockSamples { get; }
        public int MacroblockSamples { get; }
        public int VerticalScale(int plane) => plane == 0 ? 1 : ChromaVerticalScale;
        public bool HasBidirectionalMotion => referenceLists == 2;
        public Span<byte> Modes
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                ObjectDisposedException.ThrowIf(lumaModes.IsEmpty, this);
                return lumaModes.Span;
            }
        }
        public Span<byte> Quantizers => Metadata.Slice(quantizersOffset, macroblocks);
        public Span<H264MacroblockFlags> MacroblockFlags =>
            MemoryMarshal.Cast<byte, H264MacroblockFlags>(Metadata.Slice(quantizersOffset + macroblocks, macroblocks));
        internal bool HasSwitchingSlices { get; set; }
        internal bool HasSwitchingIntra { get; private set; }

        internal void SetSwitchingIntra(int address)
        {
            HasSwitchingIntra = true;
            MacroblockFlags[address] |= H264MacroblockFlags.SwitchingIntra;
        }

        internal bool IsSwitchingIntra(int address) =>
            (MacroblockFlags[address] & H264MacroblockFlags.SwitchingIntra) != 0;

        private Span<byte> Metadata
        {
            get
            {
                ObjectDisposedException.ThrowIf(metadata.IsEmpty, this);
                return metadata.Span;
            }
        }

        public bool Uses8x8Transform(int address) => MacroblockFlags[address].HasFlag(H264MacroblockFlags.Transform8x8);

        public void Set8x8Transform(int address, bool enabled)
        {
            ref H264MacroblockFlags flags = ref MacroblockFlags[address];
            flags = enabled ? flags | H264MacroblockFlags.Transform8x8 : flags & ~H264MacroblockFlags.Transform8x8;
        }

        public Span<byte> Counts(int index)
        {
            if (packedResiduals)
            {
                throw new InvalidOperationException("This H.264 picture stores coded block flags.");
            }
            return index switch
            {
                0 => Metadata[..lumaBlocks],
                1 => Metadata.Slice(lumaBlocks, chromaBlocks),
                2 => Metadata.Slice(lumaBlocks + chromaBlocks, chromaBlocks),
                _ => throw new ArgumentOutOfRangeException(nameof(index))
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int BlockIndex(int plane, int x, int y) => (y / 4) * (Stride(plane) / 4) + x / 4;
        public int Stride(int plane) => Width / HorizontalScale(plane);

        public int NeighbourCount(int plane, int x, int y)
        {
            if (Layout.MacroblockAdaptiveFrameField)
            {
                return MappedNeighbourCount(plane, x, y);
            }
            Span<byte> counts = Counts(plane);
            int index = BlockIndex(plane, x, y);
            int scale = HorizontalScale(plane);
            int verticalScale = VerticalScale(plane);
            bool hasLeft = IsInCurrentSlice(x * scale - 1, y * verticalScale);
            bool hasTop = IsInCurrentSlice(x * scale, y * verticalScale - 1);
            int left = hasLeft ? counts[index - 1] : 0;
            int top = hasTop ? counts[index - Stride(plane) / 4] : 0;
            return !hasLeft ? top : !hasTop ? left : (left + top + 1) >> 1;
        }

        public int PredictedMode(int x, int y, bool constrained = false)
        {
            if (Layout.MacroblockAdaptiveFrameField)
            {
                (int left, int top) = MappedBlockIndices(0, x, y);
                return left < 0 || top < 0 ? 2 : PredictedModeFromBlocks(left, top, constrained);
            }
            if (!IsInCurrentSlice(x - 1, y) || !IsInCurrentSlice(x, y - 1))
            {
                return 2;
            }
            int index = BlockIndex(0, x, y);
            return PredictedModeFromBlocks(index - 1, index - Width / 4, constrained);
        }

        private int PredictedModeFromBlocks(int leftIndex, int topIndex, bool constrained)
        {
            Span<byte> modes = Modes;
            int left = modes[leftIndex] & 127;
            int top = modes[topIndex] & 127;
            if (left == 127 || top == 127 || (constrained && (left == InterMode || top == InterMode)))
            {
                return 2;
            }
            return Math.Min(left == InterMode ? 2 : left, top == InterMode ? 2 : top);
        }

        public void SetLumaMode(int x, int y, int mode) => Modes[BlockIndex(0, x, y)] = (byte)(mode | 128);

        public void SetLuma8x8Mode(int x, int y, int mode)
        {
            int first = BlockIndex(0, x, y);
            Span<byte> modes = Modes;
            byte pending = (byte)(mode | 128);
            modes.Slice(first, 2).Fill(pending);
            modes.Slice(first + Width / 4, 2).Fill(pending);
        }

        public void WriteBlock(int plane, int x, int y, ReadOnlySpan<byte> prediction, ReadOnlySpan<int> residual) =>
            WriteBlock(plane, x, y, prediction, 4, residual, 4);

        public void Reconstruct4x4(int plane, int x, int y, ReadOnlySpan<byte> prediction, int predictionStride,
            ReadOnlySpan<int> levels, int qp, int? scaledDc = null, bool field = false, ReadOnlySpan<byte> scaling = default)
        {
            if (scaling.IsEmpty && Vector128.IsHardwareAccelerated)
            {
                (int offset, int stride) = SampleLocation(plane, x, y);
                if (H264InverseTransform.TryReconstruct4x4(levels, qp, scaledDc, prediction, predictionStride,
                    Plane(plane)[(offset * SampleBytes)..], stride, maximum: MaximumSample, field: field))
                {
                    if (plane == 0 || FullResolutionChroma)
                    {
                        Modes[BlockIndex(plane, x, y)] &= 127;
                    }
                    return;
                }
            }
            Span<int> residual = stackalloc int[16];
            H264InverseTransform.Residual4x4(levels, qp, residual, scaledDc,
                plane == 0 ? Sequence.LumaBitDepth : Sequence.ChromaBitDepth, field, scaling);
            WriteBlock(plane, x, y, prediction, predictionStride, residual, 4);
        }

        internal void ReconstructLuma8x8(int plane, int x, int y, ReadOnlySpan<byte> prediction,
            int predictionStride, ReadOnlySpan<int> coefficients, int qp, bool field, ReadOnlySpan<byte> scaling)
        {
            if (scaling.IsEmpty && TryWriteInverse8x8(plane, x, y, prediction, predictionStride, coefficients, qp, field))
            {
                return;
            }

            Span<int> residual = stackalloc int[64];
            H264InverseTransform8x8.Residual(coefficients, qp, residual,
                plane == 0 ? Sequence.LumaBitDepth : Sequence.ChromaBitDepth, field, scaling);
            WriteLuma8x8(x, y, prediction, predictionStride, residual, plane);
        }

        internal void WritePreparedLuma8x8(int x, int y, ReadOnlySpan<byte> prediction,
            int predictionStride, Span<int> coefficients, H264ResidualSymmetry symmetry)
        {
            (int offset, int stride) = SampleLocation(0, x, y);
            H264VectorInverse8x8.WritePrepared(coefficients, symmetry, prediction, predictionStride, Plane(0)[offset..], stride);
            MarkReconstructed(BlockIndex(0, x, y), Stride(0) / 4, 2);
        }

        private bool TryWriteInverse8x8(int plane, int x, int y, ReadOnlySpan<byte> prediction,
            int predictionStride, ReadOnlySpan<int> coefficients, int qp, bool field)
        {
            if (!H264VectorInverse8x8.IsSupported)
            {
                return false;
            }
            (int offset, int stride) = SampleLocation(plane, x, y);
            if (!H264VectorInverse8x8.TryWrite(coefficients, qp, prediction, predictionStride,
                Plane(plane)[(offset * SampleBytes)..], stride, MaximumSample, field))
            {
                return false;
            }
            if (plane == 0 || FullResolutionChroma)
            {
                MarkReconstructed(BlockIndex(plane, x, y), Stride(plane) / 4, 2);
            }
            return true;
        }

        public void WriteLuma8x8(int x, int y, ReadOnlySpan<byte> prediction, int predictionStride, ReadOnlySpan<int> residual, int plane) =>
            WriteBlock(plane, x, y, prediction, predictionStride, residual, 8);

        private void WriteBlock(int plane, int x, int y, ReadOnlySpan<byte> prediction, int predictionStride, ReadOnlySpan<int> residual, int size)
        {
            (int offset, int stride) = SampleLocation(plane, x, y);
            Span<byte> pixels = Plane(plane);
            if (SampleBytes == 1)
            {
                H264SampleReconstruction.Write(prediction, predictionStride, residual, size, pixels[offset..], stride);
            }
            else
            {
                H264HighPrecisionReconstruction.Write(MemoryMarshal.Cast<byte, ushort>(prediction), predictionStride, residual, size,
                    MemoryMarshal.Cast<byte, ushort>(pixels)[offset..], stride, MaximumSample);
            }
            if (plane == 0 || FullResolutionChroma)
            {
                MarkReconstructed(BlockIndex(plane, x, y), Stride(plane) / 4, size / 4);
            }
        }

        public static (int X, int Y) LumaBlockPosition(int index) =>
            (((index / 4) % 2) * 8 + (index % 2) * 4, (index / 8) * 8 + ((index % 4) / 2) * 4);

        public void Dispose()
        {
            lumaPixels = default;
            firstChromaPixels = default;
            secondChromaPixels = default;
            alphaPixels = default;
            metadata = default;
            lumaModes = default;
            if (!borrowedSlice)
            {
                writablePixels?.Dispose();
                publishedPixels?.Dispose();
                SliceMap?.Dispose();
                storage.Dispose();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsInCurrentSlice(int x, int y)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            {
                return false;
            }
            if (mappedMacroblock >= 0)
            {
                int address = Grid.Address(x, y);
                return address <= mappedMacroblock && SliceOwners[address] == SliceOwners[mappedMacroblock];
            }
            return FirstMacroblock == 0 || (y >> 4) * Sequence.WidthInMbs + (x >> 4) >= FirstMacroblock;
        }

        private bool IsAvailable(int x, int y, bool constrained, bool allowSwitchingIntra = false)
        {
            if (!IsInCurrentSlice(x, y))
            {
                return false;
            }
            byte mode = Modes[(y >> 2) * (Width >> 2) + (x >> 2)];
            return mode < 128 && (!constrained || (mode != InterMode &&
                (!HasSwitchingIntra || allowSwitchingIntra || !IsSwitchingIntra(Grid.Address(x, y)))));
        }
    }
}
