// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal readonly record struct Av1SequenceHeader(int Width, int Height, bool Monochrome, bool SeparateUvDeltaQ, int ChromaPosition, bool Superblock128,
        bool FilterIntra, bool IntraEdgeFilter, bool SuperResolution, bool Cdef, bool Restoration, bool FilmGrain, bool FullRange,
        int ColorPrimaries, int TransferCharacteristics, int MatrixCoefficients, Av1SequenceTools Tools, Av1SequenceTiming? Timing = null, int BitDepth = 8,
        int OperatingPointIdc = 0, int Profile = 0, bool FullChromaWidth = false, bool FullChromaHeight = false)
    {
        internal const int MaximumCflLumaExtent = 32;

        internal int MiColumns => 2 * ((Width + 7) >> 3);
        internal int MiRows => 2 * ((Height + 7) >> 3);
        internal int CodedWidth => MiColumns * 4;
        internal int CodedHeight => MiRows * 4;
        internal int Stride => Monochrome ? CodedWidth : AlignCfl(CodedWidth);
        internal int LumaStorageHeight => Monochrome ? CodedHeight : AlignCfl(CodedHeight);
        internal int LumaSamples => checked(Stride * LumaStorageHeight);
        private int ChromaSamples => checked(PlaneWidth(1) * PlaneHeight(1));
        internal int SampleCount => checked(LumaSamples + (Monochrome ? 0 : ChromaSamples * 2));
        private int LumaBlockCount => checked(MiColumns * MiRows);
        private int ChromaBlockCount => LumaBlockCount >> (ChromaShiftX + ChromaShiftY);
        internal int DecodedBlockCount => checked(LumaBlockCount + (Monochrome ? 0 : ChromaBlockCount * 2));
        internal int SampleByteCount => BitDepth switch
        {
            8 => SampleCount,
            10 or 12 => checked(SampleCount * 2),
            _ => throw new InvalidDataException("The AV1 sample depth is invalid.")
        };
        internal int ChromaShiftX => FullChromaWidth ? 0 : 1;
        internal int ChromaShiftY => FullChromaHeight ? 0 : 1;
        internal int ContextCount => checked(PlaneContextCount(0) + (Monochrome ? 0 : PlaneContextCount(1) * 2));
        internal int PlaneContextCount(int plane) => PlaneColumns(plane) + (Av1TileDecoder<byte>.LeftContexts >> PlaneShiftY(plane));

        internal int PlaneShiftX(int plane) => PlaneShift(plane, ChromaShiftX);
        internal int PlaneShiftY(int plane) => PlaneShift(plane, ChromaShiftY);

        private int PlaneShift(int plane, int chromaShift) => plane switch
        {
            0 => 0,
            1 or 2 when !Monochrome => chromaShift,
            _ => throw new ArgumentOutOfRangeException(nameof(plane))
        };

        internal bool HasChroma(int row, int column, int width, int height) =>
            !Monochrome && (FullChromaHeight || height > 1 || (row & 1) != 0) &&
            (FullChromaWidth || width > 1 || (column & 1) != 0);

        private static int AlignCfl(int extent) => (extent + MaximumCflLumaExtent - 1) & -MaximumCflLumaExtent;

        internal int PlaneStride(int plane) => plane == 0 ? Stride : PlaneWidth(plane);
        internal int PlaneStorageHeight(int plane) => plane == 0 ? LumaStorageHeight : PlaneHeight(plane);
        internal int PlaneWidth(int plane) => CodedWidth >> PlaneShiftX(plane);
        internal int PlaneHeight(int plane) => CodedHeight >> PlaneShiftY(plane);
        internal int PlaneColumns(int plane) => MiColumns >> PlaneShiftX(plane);
        internal int PlaneRows(int plane) => MiRows >> PlaneShiftY(plane);
        internal int PlaneVisibleWidth(int plane) => (Width + PlaneShiftX(plane)) >> PlaneShiftX(plane);
        internal int PlaneVisibleHeight(int plane) => (Height + PlaneShiftY(plane)) >> PlaneShiftY(plane);
        internal int PlaneOffset(int plane) => plane switch
        {
            0 => 0,
            1 when !Monochrome => LumaSamples,
            2 when !Monochrome => checked(LumaSamples + ChromaSamples),
            _ => throw new ArgumentOutOfRangeException(nameof(plane))
        };
        internal int DecodedPlaneOffset(int plane) => plane switch
        {
            0 => 0,
            1 when !Monochrome => LumaBlockCount,
            2 when !Monochrome => checked(LumaBlockCount + ChromaBlockCount),
            _ => throw new ArgumentOutOfRangeException(nameof(plane))
        };

        internal static Av1SequenceHeader Parse(ReadOnlySpan<byte> encoded, int operatingPointIndex = 0) =>
            Parse(encoded, operatingPointIndex, out string? reason) ?? throw new NotSupportedException(reason);

        internal static Av1SequenceHeader? Parse(ReadOnlySpan<byte> encoded, int operatingPointIndex, out string? reason)
        {
            Av1BitReader bits = new(encoded);
            int profile = bits.Read(3);
            bool stillPicture = bits.Flag();
            bool reduced = bits.Flag();
            if (profile > 2)
            {
                throw new InvalidDataException("The AV1 sequence profile is reserved.");
            }
            if (reduced && !stillPicture)
            {
                throw new InvalidDataException("An AV1 reduced header requires still_picture.");
            }
            int level;
            bool tier;
            int? operatingPointIdc;
            Av1SequenceTiming? timing = null;
            if (reduced)
            {
                operatingPointIdc = operatingPointIndex == 0 ? 0 : null;
                level = bits.Read(5);
                tier = false;
            }
            else
            {
                timing = Av1SequenceTiming.Read(ref bits, operatingPointIndex, out Av1OperatingPoint defaultPoint, out Av1OperatingPoint? selected);
                level = defaultPoint.Level;
                tier = defaultPoint.Tier;
                operatingPointIdc = selected?.Idc;
            }
            int widthBits = bits.Read(4) + 1;
            int heightBits = bits.Read(4) + 1;
            int width = bits.Read(widthBits) + 1;
            int height = bits.Read(heightBits) + 1;
            int deltaIdBits = 0;
            int frameIdBits = 0;
            if (!reduced && bits.Flag())
            {
                deltaIdBits = bits.Read(4) + 2;
                frameIdBits = deltaIdBits + bits.Read(3) + 1;
                if (frameIdBits > 16)
                {
                    throw new InvalidDataException("The AV1 frame identifier length exceeds sixteen bits.");
                }
            }
            bool largeSuperblock = bits.Flag();
            bool filterIntra = bits.Flag();
            bool edgeFilter = bits.Flag();
            Av1SequenceTools tools = ReadTools(ref bits, reduced, widthBits, heightBits, level, tier, frameIdBits, deltaIdBits);
            bool superResolution = bits.Flag();
            bool cdef = bits.Flag();
            bool restoration = bits.Flag();
            Av1SequenceColor color = Av1SequenceColor.Read(ref bits, profile);
            bool filmGrain = bits.Flag();
            bits.Finish();
            if (operatingPointIdc is null)
            {
                reason = "The selected AV1 operating point is absent from the sequence header.";
                return null;
            }
            reason = null;
            return new(width, height, color.Monochrome, color.SeparateUvDeltaQ, color.ChromaPosition, largeSuperblock, filterIntra, edgeFilter, superResolution, cdef, restoration,
                filmGrain, color.FullRange, color.Primaries, color.Transfer, color.Matrix, tools, timing, color.BitDepth, operatingPointIdc.Value, profile, color.FullChromaWidth, color.FullChromaHeight);
        }

        private static Av1SequenceTools ReadTools(ref Av1BitReader bits, bool reduced, int widthBits, int heightBits, int level, bool tier, int frameIdBits, int deltaIdBits)
        {
            int screenContent = 2;
            int integerMotion = 2;
            int orderBits = 0;
            bool interIntra = false;
            bool maskedCompound = false;
            bool warpedMotion = false;
            bool dualFilter = false;
            bool jointCompound = false;
            bool referenceMotion = false;
            if (!reduced)
            {
                interIntra = bits.Flag();
                maskedCompound = bits.Flag();
                warpedMotion = bits.Flag();
                dualFilter = bits.Flag();
                bool orderHint = bits.Flag();
                if (orderHint)
                {
                    jointCompound = bits.Flag();
                    referenceMotion = bits.Flag();
                }
                if (!bits.Flag())
                {
                    screenContent = bits.Flag() ? 1 : 0;
                }
                if (screenContent > 0 && !bits.Flag())
                {
                    integerMotion = bits.Flag() ? 1 : 0;
                }
                if (orderHint)
                {
                    orderBits = bits.Read(3) + 1;
                }
            }
            return new(reduced, widthBits, heightBits, orderBits, screenContent, integerMotion, level, tier, frameIdBits, deltaIdBits, interIntra, maskedCompound, warpedMotion, dualFilter, jointCompound, referenceMotion);
        }
    }
}
