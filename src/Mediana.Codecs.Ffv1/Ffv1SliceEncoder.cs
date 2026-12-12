// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Core.Video;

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
            uint crc = Ffv1Crc.Calculate(output.Written.Slice(start, payload + sizeof(uint)));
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
            ReadOnlySpan<byte> above = [];
            ReadOnlySpan<byte> aboveTwo = [];
            for (int row = 0; row < height; row++)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> current = frame.GetRow(plane, y + row).Slice(x, width);
                int left = above.IsEmpty ? 0 : above[0];
                int diagonal = aboveTwo.IsEmpty ? 0 : aboveTwo[0];
                for (int column = 0; column < current.Length; column++)
                {
                    int top = above.IsEmpty ? 0 : above[column];
                    int right = above.IsEmpty ? 0 : above[Math.Min(column + 1, width - 1)];
                    int context = quantizers[(left - diagonal) & 255] + quantizers[256 + ((diagonal - top) & 255)]
                        + quantizers[512 + ((top - right) & 255)];
                    int prediction = Math.Clamp(left + top - diagonal, Math.Min(left, top), Math.Max(left, top));
                    int difference = current[column] - prediction;
                    int residual = unchecked((sbyte)(context < 0 ? -difference : difference));
                    int offset = Math.Abs(context) * Ffv1FrameModel.StateBytes;
                    range.WriteSymbol(states.Slice(offset, Ffv1FrameModel.StateBytes), residual, signed: true);
                    diagonal = top;
                    left = current[column];
                }
                aboveTwo = above;
                above = current;
            }
        }

        private static int Scale(int index, int extent, int slices) => (int)((long)index * extent / slices);
    }
}
