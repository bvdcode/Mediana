// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Codecs.Ffv1
{
    internal static class Ffv1SliceEncoder
    {
        private const int FooterBytes = 8;
        private const int MaximumPayloadBytes = 0xFF_FFFF;
        private const int ProgressivePicture = 3;

        internal static void Encode(VideoFrame frame, Ffv1EncodingConfiguration layout, int column, int row,
            MediaBufferBuilder output, int initialCapacity, scoped Span<byte> probabilities, CancellationToken token)
        {
            int start = output.Length;
            Ffv1RangeWriter range = new(output, initialCapacity);
            if (column == 0 && row == 0)
            {
                byte state = 128;
                range.WriteBit(ref state, true);
            }
            WriteHeader(ref range, column, row, frame.Format.SampleAspectRatio);
            int x = Scale(column, frame.Format.Width, layout.Columns);
            int y = Scale(row, frame.Format.Height, layout.Rows);
            int width = Scale(column + 1, frame.Format.Width, layout.Columns) - x;
            int height = Scale(row + 1, frame.Format.Height, layout.Rows) - y;
            probabilities.Fill(128);
            int modelBytes = Ffv1EncodingConfiguration.Quantizer.StateSize(rice: false);
            EncodePlane(ref range, frame, 0, x, y, width, height, probabilities[..modelBytes], token);
            int sx = layout.HorizontalSubsampling;
            int sy = layout.VerticalSubsampling;
            int chromaWidth = (width - 1) / sx + 1;
            int chromaHeight = (height - 1) / sy + 1;
            for (int plane = 1; plane < frame.Planes.Count; plane++)
            {
                EncodePlane(ref range, frame, plane, x / sx, y / sy, chromaWidth, chromaHeight, probabilities[modelBytes..], token);
            }
            range.Finish(sentinel: true);
            int payload = output.Length - start;
            if (payload > MaximumPayloadBytes)
            {
                throw new NotSupportedException("The encoded FFV1 slice exceeds its 24-bit payload length.");
            }
            Span<byte> footer = output.Append(FooterBytes, initialCapacity);
            BinaryPrimitives.WriteUInt32BigEndian(footer, (uint)payload << 8);
            uint crc = NonReflectedIeeeCrc32.Compute(output.Written.Slice(start, payload + sizeof(uint)));
            BinaryPrimitives.WriteUInt32BigEndian(footer[sizeof(uint)..], crc);
        }

        private static void WriteHeader(ref Ffv1RangeWriter range, int x, int y, SampleAspectRatio? aspectRatio)
        {
            Span<byte> state = stackalloc byte[Ffv1FrameModel.StateBytes];
            state.Fill(128);
            range.WriteSymbol(state, x);
            range.WriteSymbol(state, y);
            range.WriteSymbol(state, 0); // Slice width minus one.
            range.WriteSymbol(state, 0); // Slice height minus one.
            range.WriteSymbol(state, 0); // Luma quantization table index.
            range.WriteSymbol(state, 0); // Chroma quantization table index.
            range.WriteSymbol(state, ProgressivePicture);
            range.WriteSymbol(state, aspectRatio?.Numerator ?? 0);
            range.WriteSymbol(state, aspectRatio?.Denominator ?? 0);
        }

        private static void EncodePlane(ref Ffv1RangeWriter range, VideoFrame frame, int plane, int x, int y, int width, int height,
            scoped Span<byte> states, CancellationToken token)
        {
            ReadOnlySpan<short> quantizers = Ffv1EncodingConfiguration.Quantizer.Values;
            token.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> above = frame.GetRow(plane, y).Slice(x, width);
            EncodeFirstRow(ref range, above, quantizers, states);
            int precedingRowFirstSample = 0;
            for (int row = 1; row < height; row++)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> current = frame.GetRow(plane, y + row).Slice(x, width);
                int left = above[0];
                int diagonal = precedingRowFirstSample;
                int top = left;
                for (int column = 0; column < current.Length - 1; column++)
                {
                    int right = above[column + 1];
                    int sample = current[column];
                    EncodeSample(ref range, states, quantizers, sample, left, top, diagonal, right);
                    diagonal = top;
                    top = right;
                    left = sample;
                }
                EncodeSample(ref range, states, quantizers, current[^1], left, top, diagonal, top);
                precedingRowFirstSample = above[0];
                above = current;
            }
        }

        private static void EncodeFirstRow(ref Ffv1RangeWriter range, scoped ReadOnlySpan<byte> row,
            scoped ReadOnlySpan<short> quantizers, scoped Span<byte> states)
        {
            int left = 0;
            foreach (int sample in row)
            {
                EncodeResidual(ref range, states, sample - left, quantizers[left]);
                left = sample;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void EncodeSample(ref Ffv1RangeWriter range, scoped Span<byte> states, scoped ReadOnlySpan<short> quantizers,
            int sample, int left, int top, int diagonal, int right)
        {
            int context = quantizers[(left - diagonal) & 255] + quantizers[256 + ((diagonal - top) & 255)]
                + quantizers[512 + ((top - right) & 255)];
            int gradient = left + top - diagonal;
            int prediction = Math.Min(Math.Max(gradient, Math.Min(left, top)), Math.Max(left, top));
            EncodeResidual(ref range, states, sample - prediction, context);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void EncodeResidual(ref Ffv1RangeWriter range, scoped Span<byte> states, int difference, int context)
        {
            int residual = unchecked((sbyte)(context < 0 ? -difference : difference));
            int offset = Math.Abs(context) * Ffv1FrameModel.StateBytes;
            range.WriteSymbol(states.Slice(offset, Ffv1FrameModel.StateBytes), residual, signed: true);
        }

        private static int Scale(int index, int extent, int slices) => (int)((long)index * extent / slices);
    }
}
