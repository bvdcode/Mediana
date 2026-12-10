// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.IO;

namespace Mediana.Codecs.Hevc
{
    /// <summary>
    /// Reads quantized transform coefficients in reverse grouped scan order (HEVC 7.3.8.11).
    /// </summary>
    /// <remarks>
    /// Output belongs to the caller and is cleared before use. Coordinates map to
    /// coefficients[y * (1 &lt;&lt; log2Size) + x]. Levels are checked against the signalled
    /// transform range before dequantization. Contexts remain slice-local.
    /// </remarks>
    internal class ResidualDecoder(HevcCabacReader reader, PictureParameters picture)
    {
        private const uint InitialGroupLevels = 0x55555555;
        private const uint GreaterOneLevelMask = 0xAAAAAAAA;
        private readonly HevcSequenceRangeExtension range = picture.Sequence.RangeExtension;
        private readonly bool fullResolutionChroma = picture.Sequence.ChromaFormat == 3;

        public (bool Skip, HevcRdpcmDirection Rdpcm) Read(Span<int> coefficients, int log2Size, int component, int intraMode, bool bypass)
        {
            int size = 1 << log2Size;
            Span<int> output = coefficients.Slice(0, size * size);
            output.Clear();
            int chromaCategory = component == 0 ? 0 : 1;
            bool skip = picture.TransformSkip && !bypass && log2Size <= picture.Log2MaxTransformSkipSize &&
                reader.Read(CabacElement.TransformSkip, chromaCategory);
            bool transformBypassed = skip || bypass;
            HevcRdpcmDirection rdpcm = ReadRdpcm(intraMode, chromaCategory, transformBypassed);
            bool hideSign = picture.SignDataHiding && !bypass && rdpcm == HevcRdpcmDirection.None;
            int riceClass = range.PersistentRice ? (component == 0 ? 2 : 0) + (transformBypassed ? 1 : 0) : -1;
            bool useSkipContexts = range.TransformSkipContexts && transformBypassed;
            int scanIndex = ScanIndex(log2Size, component, intraMode);
            int prefixX = LastPrefix(log2Size, component, CabacElement.LastX);
            int prefixY = LastPrefix(log2Size, component, CabacElement.LastY);
            int lastX = LastPosition(prefixX);
            int lastY = LastPosition(prefixY);
            if (scanIndex == 2)
            {
                (lastX, lastY) = (lastY, lastX);
            }
            int lastOffset = (lastY * size) + lastX;
            ReadOnlySpan<int> scan = CoefficientScan.Block(log2Size, scanIndex);
            int last = scan.IndexOf(lastOffset);
            if (last < 0)
            {
                throw new InvalidDataException("Last coefficient exceeds the transform block.");
            }
            Span<byte> codedGroups = stackalloc byte[64];
            codedGroups.Clear();
            int groupWidth = size / 4;
            int previousGreater = 1;
            HevcTransformPrecision precision = picture.Sequence.TransformPrecision(component);
            Span<int> positions = stackalloc int[16];
            for (int group = last / 16; group >= 0; group--)
            {
                int firstOffset = scan[group * 16];
                int gx = (firstOffset % size) / 4;
                int gy = firstOffset / size / 4;
                bool coded = (group == 0) || (group == (last / 16)) || reader.Read(CabacElement.CodedSubBlock,
                    CoefficientContexts.Group(gx, gy, groupWidth, component, codedGroups));
                codedGroups[(gy * groupWidth) + gx] = coded ? (byte)1 : (byte)0;
                if (!coded)
                {
                    continue;
                }
                int count = useSkipContexts
                    ? ReadSignificantPositions(positions, CoefficientContexts.TransformSkipGroup(chromaCategory), group, last,
                        CabacElement.TransformSkipSignificantCoefficient)
                    : ReadSignificantPositions(positions,
                        CoefficientContexts.SignificantGroup(gx, gy, log2Size, scanIndex, component, codedGroups), group, last,
                        CabacElement.SignificantCoefficient);

                if (count != 0)
                {
                    ReadLevels(output, scan.Slice(group * 16, 16), positions.Slice(0, count), group, component,
                        hideSign, riceClass, precision, ref previousGreater);
                }
            }

            return (skip, rdpcm);
        }

        private HevcRdpcmDirection ReadRdpcm(int intraMode, int chromaCategory, bool transformBypassed)
        {
            if (!transformBypassed) { return HevcRdpcmDirection.None; }
            if (intraMode >= 0 && range.ImplicitRdpcm)
            {
                return intraMode switch
                {
                    10 => HevcRdpcmDirection.Horizontal,
                    26 => HevcRdpcmDirection.Vertical,
                    _ => HevcRdpcmDirection.None
                };
            }
            if (intraMode < 0 && range.ExplicitRdpcm && reader.Read(CabacElement.ExplicitRdpcm, chromaCategory))
            {
                if (reader.Read(CabacElement.ExplicitRdpcmDirection, chromaCategory)) { return HevcRdpcmDirection.Vertical; }
                return HevcRdpcmDirection.Horizontal;
            }
            return HevcRdpcmDirection.None;
        }

        private void ReadLevels(Span<int> output, ReadOnlySpan<int> scan, ReadOnlySpan<int> positions,
            int group, int component, bool hideSign, int riceClass, HevcTransformPrecision precision, ref int previousGreater)
        {
            uint levels = ReadGreaterFlags(positions.Length, group, component, ref previousGreater, out int firstGreater);
            if (range.BypassAlignment && HasEscapeData(positions.Length, levels, firstGreater))
            {
                reader.AlignBypass();
            }

            bool hidden = hideSign && ((positions[0] - positions[positions.Length - 1]) > 3);
            int signCount = positions.Length - (hidden ? 1 : 0);
            int signs = reader.Bits(signCount) << (32 - signCount);
            bool persistentRice = riceClass >= 0;
            int rice = persistentRice ? reader.InitialRiceParameter(riceClass) : 0;
            int previousAbsolute = 0;
            int sum = 0;
            int minimum = precision.MinimumCoefficient;
            int maximum = precision.MaximumCoefficient;
            int extendedLog2Range = precision.Extended ? precision.Log2CoefficientRange : 0;
            for (int i = 0; i < positions.Length; i++)
            {
                int level = (int)(levels & 3);
                levels >>= 2;
                int threshold = i < 8 ? (i == firstGreater ? 3 : 2) : 1;
                if (level == threshold)
                {
                    if (previousAbsolute > (3 << rice))
                    {
                        rice = persistentRice ? rice + 1 : Math.Min(4, rice + 1);
                    }
                    int remaining = reader.RemainingLevel(rice, extendedLog2Range);
                    level += remaining;
                    if (persistentRice && previousAbsolute == 0 && level <= -minimum)
                    {
                        reader.UpdateRiceStatistic(riceClass, remaining);
                    }
                    previousAbsolute = level;
                }

                sum += level;
                bool negative = signs < 0;
                signs <<= 1;
                if (hidden && (i == (positions.Length - 1)) && ((sum & 1) != 0))
                {
                    negative = !negative;
                }
                int signed = negative ? -level : level;
                if (signed < minimum || signed > maximum)
                {
                    throw new InvalidDataException("HEVC transform coefficient exceeds the signalled precision.");
                }
                output[scan[positions[i]]] = signed;
            }
        }

        private static bool HasEscapeData(int count, uint levels, int firstGreater) =>
            count > 8 || BitOperations.PopCount(levels & GreaterOneLevelMask) > 1 ||
            firstGreater >= 0 && ((levels >> (2 * firstGreater)) & 3) == 3;

        private int LastPrefix(int log2Size, int component, CabacElement element)
        {
            int offset = component == 0 ? (3 * (log2Size - 2)) + ((log2Size - 1) >> 2) : 15;
            int shift = component == 0 ? (log2Size + 1) >> 2 : log2Size - 2;
            int prefix = 0;
            while ((prefix < ((2 * log2Size) - 1)) && reader.Read(element, offset + (prefix >> shift)))
            {
                prefix++;
            }
            return prefix;
        }

        private int LastPosition(int prefix)
        {
            if (prefix < 4)
            {
                return prefix;
            }
            int suffixLength = (prefix >> 1) - 1;
            return ((2 + (prefix & 1)) << suffixLength) + reader.Bits(suffixLength);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ScanIndex(int log2Size, int component, int intraMode)
        {
            int scanIndex = 0;
            if ((log2Size == 2) || ((log2Size == 3) && ((component == 0) || fullResolutionChroma)))
            {
                if ((intraMode >= 6) && (intraMode <= 14))
                {
                    scanIndex = 2;
                }
                else if ((intraMode >= 22) && (intraMode <= 30))
                {
                    scanIndex = 1;
                }
            }
            return scanIndex;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ReadSignificantPositions(Span<int> positions, ReadOnlySpan<byte> contexts, int group, int last,
            CabacElement significantCoefficient)
        {
            int count = 0;
            bool inferDc = (group != 0) && (group != (last / 16));
            int upper = group == (last / 16) ? last % 16 : 15;
            for (int n = upper; n >= 0; n--)
            {
                bool significant = (((group * 16) + n) == last) || ((n == 0) && inferDc) ||
                    reader.Read(significantCoefficient, contexts[n]);
                if (significant)
                {
                    positions[count++] = n;
                    inferDc = false;
                }
            }
            return count;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint ReadGreaterFlags(int count, int group, int component, ref int previousGreater, out int firstGreater)
        {
            uint levels = InitialGroupLevels;
            int contextSet = (component == 0) && (group != 0) ? 2 : 0;
            if (previousGreater == 0)
            {
                contextSet++;
            }
            int greaterContext = 1;
            firstGreater = -1;
            for (int i = 0; i < Math.Min(count, 8); i++)
            {
                int context = (contextSet * 4) + Math.Min(3, greaterContext) + (component == 0 ? 0 : 16);
                bool greater = reader.Read(CabacElement.GreaterOne, context);
                if (greater)
                {
                    levels += 1u << (2 * i);
                    if (firstGreater == -1)
                    {
                        firstGreater = i;
                    }
                    greaterContext = 0;
                }
                else if (greaterContext > 0)
                {
                    greaterContext++;
                }
            }

            previousGreater = greaterContext;
            if ((firstGreater >= 0) && reader.Read(CabacElement.GreaterTwo, contextSet + (component == 0 ? 0 : 4)))
            {
                levels += 1u << (2 * firstGreater);
            }
            return levels;
        }
    }
}
