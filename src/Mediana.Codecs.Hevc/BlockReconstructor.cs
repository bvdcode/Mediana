// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;

namespace Mediana.Codecs.Hevc
{
    /// <summary>
    /// Combines prediction with decoded residuals using one worker's reusable storage.
    /// </summary>
    /// <remarks>
    /// Scratch arrays and the pooled transform intermediate belong to the current worker.
    /// Completed samples are copied into picture-owned planes before the next block reuses
    /// scratch storage. Transform skip uses the sequence's residual shift after scaling.
    /// </remarks>
    internal class BlockReconstructor(DecodedPicture picture, ResidualDecoder residualDecoder,
        PictureParameters parameters, QuantizationGroup quantization, ReconstructionWorkspace workspace,
        CodingBlockMap blocks, PicturePartitions? partitions = null)
    {
        private readonly PicturePartitions? predictionRegions = partitions is not null &&
            (partitions.Slices.Count > 1 || parameters.Tiles.ColumnCount > 1 || parameters.Tiles.RowCount > 1)
            ? partitions : null;

        public void ReadPcm(BitReader reader, int x, int y, int size, HevcPcmParameters pcm)
        {
            picture.Luma.ReadPcm(reader, x, y, size, size, pcm.LumaDepth);
            if (picture.Cb is SamplePlane cb && picture.Cr is SamplePlane cr)
            {
                int scaleX = parameters.Sequence.SubWidthC;
                int scaleY = parameters.Sequence.SubHeightC;
                cb.ReadPcm(reader, x / scaleX, y / scaleY, size / scaleX, size / scaleY, pcm.ChromaDepth);
                cr.ReadPcm(reader, x / scaleX, y / scaleY, size / scaleX, size / scaleY, pcm.ChromaDepth);
            }
        }

        public void Reconstruct(int x, int y, int log2Size, int component, int mode, bool coded, bool bypass,
            bool intra = true, bool retainLumaResidual = false, int crossComponentScale = 0)
        {
            Span<int> coefficients = workspace.Coefficients;
            Span<int> prediction = workspace.Prediction;
            SamplePlane plane = Plane(component);
            int size = 1 << log2Size;
            int depth = plane.BitDepth;
            HevcSequenceRangeExtension range = parameters.Sequence.RangeExtension;
            if (intra)
            {
                int referenceLength = 2 * size + 1;
                Span<int> top = stackalloc int[65];
                Span<int> left = stackalloc int[65];
                if (!ReadIntraReferences(plane, x, y, component, top[..referenceLength], left[..referenceLength]))
                {
                    IntraReferenceSamples.Substitute(top, left, size, depth);
                }
                IntraPredictor.Predict(top, left, prediction, size, mode, depth, component == 0,
                    parameters.Sequence.StrongIntraSmoothing, parameters.Sequence.ChromaFormat == 3,
                    filterReferences: !range.IntraSmoothingDisabled,
                    filterAngularBoundary: !(range.ImplicitRdpcm && bypass));
            }
            Span<int> output = workspace.Residual.Slice(0, size * size);
            output.Clear();
            if (coded)
            {
                (bool skip, HevcRdpcmDirection rdpcm) = residualDecoder.Read(coefficients, log2Size, component, intra ? mode : -1, bypass);
                if (bypass)
                {
                    coefficients.Slice(0, size * size).CopyTo(output);
                }
                else
                {
                    int qp = quantization.ForComponent(component);
                    ScalingLists scaling = skip && log2Size > 2 ? ScalingLists.Flat : parameters.Scaling;
                    HevcTransformPrecision precision = parameters.Sequence.TransformPrecision(component);
                    CoefficientMath.Dequantize(coefficients, scaling, component + (intra ? 0 : 3), qp, log2Size, precision);

                    if (skip)
                    {
                        int shift = precision.ResidualShift - (5 + log2Size);
                        if (shift > 0)
                        {
                            int rounding = 1 << (shift - 1);
                            for (int i = 0; i < output.Length; i++)
                            {
                                output[i] = (coefficients[i] + rounding) >> shift;
                            }
                        }
                        else
                        {
                            for (int i = 0; i < output.Length; i++)
                            {
                                output[i] = coefficients[i] << -shift;
                            }
                        }
                    }
                    else
                    {
                        IntegerTransform.Inverse(coefficients, output, size, precision, intra && component == 0, workspace.Transform);
                    }
                }
                if ((skip || bypass) && intra && log2Size == 2 && range.TransformSkipRotation) { output.Reverse(); }
                RestoreResidualDifferences(output, size, rdpcm);
            }

            if (retainLumaResidual) { output.CopyTo(workspace.CrossComponentLuma); }
            if (crossComponentScale != 0)
            {
                ReadOnlySpan<int> luma = workspace.CrossComponentLuma[..output.Length];
                int depthDifference = parameters.Sequence.LumaBitDepth - depth;
                for (int i = 0; i < output.Length; i++)
                {
                    long reference = depthDifference >= 0 ? luma[i] >> depthDifference : (long)luma[i] << -depthDifference;
                    output[i] += (int)((crossComponentScale * reference) >> 3);
                }
            }

            if (intra) { plane.Store(x, y, size, prediction, output); }
            else if (coded || crossComponentScale != 0) { plane.AddResidual(x, y, size, output); }
            else { plane.MarkAvailable(x, y, size, size); }
        }

        private static void RestoreResidualDifferences(Span<int> output, int size, HevcRdpcmDirection direction)
        {
            switch (direction)
            {
                case HevcRdpcmDirection.None:
                    return;
                case HevcRdpcmDirection.Horizontal:
                    for (int y = 0; y < size; y++)
                    {
                        Span<int> row = output.Slice(y * size, size);
                        for (int x = 1; x < row.Length; x++) { row[x] += row[x - 1]; }
                    }
                    break;
                case HevcRdpcmDirection.Vertical:
                    for (int i = size; i < output.Length; i++) { output[i] += output[i - size]; }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(direction));
            }
        }

        private bool ReadIntraReferences(SamplePlane plane, int x, int y, int component, Span<int> top, Span<int> left)
        {
            if (predictionRegions is null && !parameters.ConstrainedIntraPrediction)
            {
                return plane.ReadIntraReferences(x, y, top, left, uint.MaxValue, uint.MaxValue, cornerAllowed: true);
            }

            int scaleX = component == 0 ? 1 : parameters.Sequence.SubWidthC;
            int scaleY = component == 0 ? 1 : parameters.Sequence.SubHeightC;
            int currentX = x * scaleX;
            int currentY = y * scaleY;
            int leftX = currentX - scaleX;
            int topY = currentY - scaleY;
            uint topGroups = 0;
            uint leftGroups = 0;
            // Four aligned component samples stay in one CTB and one CU even with 2:1 subsampling.
            for (int offset = 0; offset < top.Length - 1; offset += 4)
            {
                uint group = 1u << (offset / 4);
                if (CanUseReference(currentX + offset * scaleX, topY, currentX, currentY)) { topGroups |= group; }
                if (CanUseReference(leftX, currentY + offset * scaleY, currentX, currentY)) { leftGroups |= group; }
            }
            bool cornerAllowed = CanUseReference(leftX, topY, currentX, currentY);
            return plane.ReadIntraReferences(x, y, top, left, topGroups, leftGroups, cornerAllowed);
        }

        private bool CanUseReference(int x, int y, int currentX, int currentY) =>
            (predictionRegions is null || predictionRegions.SamePredictionRegion(x, y, currentX, currentY)) &&
            (!parameters.ConstrainedIntraPrediction || blocks.IsIntra(x, y));

        private SamplePlane Plane(int component)
        {
            switch (component)
            {
                case 0:
                    return picture.Luma;
                case 1:
                    return picture.Cb ?? throw new InvalidOperationException("Picture has no Cb plane.");
                case 2:
                    return picture.Cr ?? throw new InvalidOperationException("Picture has no Cr plane.");
                default:
                    throw new ArgumentOutOfRangeException(nameof(component));
            }
        }
    }
}
