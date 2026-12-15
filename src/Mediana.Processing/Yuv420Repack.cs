// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    /// <summary>Reorders samples between planar 4:2:0 and NV12, NV21, P010 or P016 at matching precision.
    /// Ignores unused P010 bits on input and clears them on output. Preserves field order and color metadata.</summary>
    public class Yuv420Repack
    {
        private readonly VideoFrameConversion conversion;
        private readonly bool split;
        private readonly int first;
        private readonly int second;
        private readonly bool wide;
        private readonly int shift;

        public Yuv420Repack(VideoFormat inputFormat, VideoPixelFormat outputPixelFormat, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(inputFormat);
            ArgumentNullException.ThrowIfNull(outputPixelFormat);
            ArgumentNullException.ThrowIfNull(allocator);
            VideoPixelFormat source = inputFormat.PixelFormat;
            split = GetPlanarFormat(source) is not null;
            VideoPixelFormat paired = split ? source : outputPixelFormat;
            VideoPixelFormat planar = split ? outputPixelFormat : source;
            if (GetPlanarFormat(paired) != planar)
            {
                throw new NotSupportedException("Repacking requires planar and two-plane YUV420 at the same precision.");
            }
            first = paired == VideoPixelFormat.Nv21 ? 2 : 1;
            second = 3 - first;
            wide = paired.Planes[0].BytesPerElement == 2;
            shift = paired == VideoPixelFormat.P010 ? 6 : 0;
            OutputFormat = new(inputFormat.Width, inputFormat.Height, outputPixelFormat, inputFormat.Color,
                inputFormat.SampleAspectRatio, inputFormat.ColorDescription, inputFormat.ScanMode, inputFormat.FullFrameHeight);
            conversion = new(inputFormat, OutputFormat, allocator, Convert);
        }

        public VideoFormat OutputFormat { get; }

        /// <summary>Returns an owned frame. Borrows the input and allocator.</summary>
        public VideoFrame Apply(VideoFrame input, CancellationToken cancellationToken = default) =>
            conversion.Apply(input, cancellationToken);

        /// <summary>Writes the tight output layout into separate caller-owned storage.</summary>
        public void Write(VideoFrame input, Span<byte> destination, CancellationToken cancellationToken = default) =>
            conversion.Write(input, destination, cancellationToken);

        internal static VideoPixelFormat? GetPlanarFormat(VideoPixelFormat pixels)
        {
            if (pixels == VideoPixelFormat.Nv12 || pixels == VideoPixelFormat.Nv21) { return VideoPixelFormat.Yuv420P8; }
            if (pixels == VideoPixelFormat.P010) { return VideoPixelFormat.Yuv420P10; }
            if (pixels == VideoPixelFormat.P016) { return VideoPixelFormat.Yuv420P16; }
            return null;
        }

        private void Convert(VideoFrame input, Span<byte> output, PlaneLayout[] planes, CancellationToken token)
        {
            for (int y = 0; y < planes[0].Height; y++)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> source = input.GetRow(0, y);
                Span<byte> target = Row(output, planes[0], y);
                if (!wide || shift == 0 && BitConverter.IsLittleEndian) { source.CopyTo(target); }
                else if (split) { UnpackWords(source, target, 2); }
                else { PackWords(source, target, 2); }
            }
            for (int y = 0; y < planes[1].Height; y++)
            {
                token.ThrowIfCancellationRequested();
                if (split)
                {
                    ReadOnlySpan<byte> pairs = input.GetRow(1, y);
                    Span<byte> a = Row(output, planes[first], y);
                    Span<byte> b = Row(output, planes[second], y);
                    if (wide)
                    {
                        UnpackWords(pairs, a, 4);
                        UnpackWords(pairs[2..], b, 4);
                    }
                    else { InterleavedChroma.Split(pairs, a, b); }
                }
                else
                {
                    Span<byte> pairs = Row(output, planes[1], y);
                    ReadOnlySpan<byte> a = input.GetRow(first, y);
                    ReadOnlySpan<byte> b = input.GetRow(second, y);
                    if (wide)
                    {
                        PackWords(a, pairs, 4);
                        PackWords(b, pairs[2..], 4);
                    }
                    else { InterleavedChroma.Join(a, b, pairs); }
                }
            }
        }

        private static Span<byte> Row(Span<byte> output, PlaneLayout plane, int y) =>
            output.Slice(plane.Offset + y * plane.Stride, plane.RowBytes);

        private void UnpackWords(ReadOnlySpan<byte> source, Span<byte> target, int step)
        {
            Span<ushort> samples = MemoryMarshal.Cast<byte, ushort>(target);
            for (int x = 0; x < samples.Length; x++)
            {
                samples[x] = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(source[(x * step)..]) >> shift);
            }
        }

        private void PackWords(ReadOnlySpan<byte> source, Span<byte> target, int step)
        {
            ReadOnlySpan<ushort> samples = MemoryMarshal.Cast<byte, ushort>(source);
            for (int x = 0; x < samples.Length; x++)
            {
                int sample = samples[x] << shift;
                if (sample > ushort.MaxValue) { throw new InvalidDataException("A planar sample exceeds its declared precision."); }
                BinaryPrimitives.WriteUInt16LittleEndian(target[(x * step)..], (ushort)sample);
            }
        }
    }
}
