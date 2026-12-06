// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Codecs.Av1
{
    internal static class Av1GrainSynthesis
    {
        private const int BlockSize = 32;
        private const int Overhang = 2;

        internal static void Apply(Av1GrainParameters parameters, int width, int height, bool monochrome,
            bool identityMatrix, ReadOnlySpan<byte> source, IReadOnlyList<PlaneLayout> sourcePlanes,
            Span<byte> target, IReadOnlyList<PlaneLayout> targetPlanes, MediaBufferAllocator allocator, CancellationToken token, int subX = 1, int subY = 1) =>
            ApplyCore(parameters, width, height, 8, monochrome, identityMatrix, source, sourcePlanes, target, targetPlanes, allocator, token, subX, subY);

        internal static void Apply(Av1GrainParameters parameters, int width, int height, int bitDepth, bool monochrome,
            bool identityMatrix, ReadOnlySpan<ushort> source, IReadOnlyList<PlaneLayout> sourcePlanes,
            Span<ushort> target, IReadOnlyList<PlaneLayout> targetPlanes, MediaBufferAllocator allocator, CancellationToken token, int subX = 1, int subY = 1)
        {
            if (bitDepth is not (10 or 12)) { throw new ArgumentOutOfRangeException(nameof(bitDepth)); }
            ApplyCore(parameters, width, height, bitDepth, monochrome, identityMatrix, source, sourcePlanes, target, targetPlanes, allocator, token, subX, subY);
        }

        private static void ApplyCore<T>(Av1GrainParameters parameters, int width, int height, int bitDepth, bool monochrome,
            bool identityMatrix, ReadOnlySpan<T> source, IReadOnlyList<PlaneLayout> sourcePlanes,
            Span<T> target, IReadOnlyList<PlaneLayout> targetPlanes, MediaBufferAllocator allocator, CancellationToken token, int subX, int subY)
            where T : unmanaged, IBinaryInteger<T>
        {
            token.ThrowIfCancellationRequested();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            int planeCount = monochrome ? 1 : 3;
            int sampleBytes = Unsafe.SizeOf<T>();
            if (sourcePlanes.Count != planeCount || targetPlanes.Count != planeCount)
            {
                throw new ArgumentException("The film-grain plane count does not match the image.");
            }
            for (int plane = 0; plane < planeCount; plane++)
            {
                int planeWidth = plane == 0 ? width : (width + subX) >> subX;
                int planeHeight = plane == 0 ? height : (height + subY) >> subY;
                ValidateLayout(sourcePlanes[plane], planeWidth, planeHeight, sampleBytes, checked(source.Length * sampleBytes));
                ValidateLayout(targetPlanes[plane], planeWidth, planeHeight, sampleBytes, checked(target.Length * sampleBytes));
            }
            if (source.Overlaps(target)) { throw new ArgumentException("Film-grain output must not overwrite reference samples.", nameof(target)); }
            int paddedWidth = checked(((width - 1) / BlockSize + 1) * BlockSize + Overhang);
            int chromaGrainLength = monochrome ? 0 : Av1GrainNoise.Length(subX, subY);
            int grainLength = Av1GrainNoise.LumaLength + 2 * chromaGrainLength;
            int lutLength = planeCount * Av1GrainScaling.Length;
            int chromaStride = paddedWidth >> subX;
            int lumaStripeLength = checked(paddedWidth * (BlockSize + Overhang));
            int chromaStripeLength = monochrome ? 0 : checked(chromaStride * ((BlockSize + Overhang) >> subY));
            int stripeLength = checked(lumaStripeLength + 2 * chromaStripeLength);
            int lumaTailLength = checked(paddedWidth * Overhang);
            int chromaTailLength = monochrome ? 0 : checked(chromaStride * (Overhang >> subY));
            int tailLength = parameters.Overlap ? checked(lumaTailLength + 2 * chromaTailLength) : 0;
            Span<Av1GrainPlane> planes = stackalloc Av1GrainPlane[planeCount];
            planes[0] = new(0, 0, paddedWidth, 0, 0, Av1GrainNoise.LumaWidth, 0);
            if (!monochrome)
            {
                int noiseStride = Av1GrainNoise.Width(subX);
                planes[1] = new(subX, subY, chromaStride, lumaStripeLength, lumaTailLength, noiseStride, Av1GrainNoise.LumaLength);
                planes[2] = new(subX, subY, chromaStride, lumaStripeLength + chromaStripeLength, lumaTailLength + chromaTailLength,
                    noiseStride, Av1GrainNoise.LumaLength + chromaGrainLength);
            }
            using WritableMediaBuffer scratch = allocator.Allocate(checked((grainLength + lutLength + stripeLength + tailLength) * sizeof(short)));
            Span<short> storage = MemoryMarshal.Cast<byte, short>(scratch.Span);
            Span<short> grains = storage[..grainLength];
            Span<short> luts = storage.Slice(grainLength, lutLength);
            Span<short> stripe = storage.Slice(grainLength + lutLength, stripeLength);
            Span<short> tail = storage.Slice(grainLength + lutLength + stripeLength, tailLength);
            Span<short> lumaGrain = grains[..Av1GrainNoise.LumaLength];
            Span<short> uGrain = grains.Slice(Av1GrainNoise.LumaLength, chromaGrainLength);
            Span<short> vGrain = grains.Slice(Av1GrainNoise.LumaLength + chromaGrainLength, chromaGrainLength);
            Av1GrainNoise.Generate(parameters, bitDepth, monochrome, subX, subY, lumaGrain, uGrain, vGrain, token);
            Av1GrainScaling.Initialize(parameters.LumaPoints.Span, luts[..Av1GrainScaling.Length]);
            if (!monochrome)
            {
                Av1GrainScaling.Initialize(parameters.ChromaScalingFromLuma ? parameters.LumaPoints.Span : parameters.U.Points.Span,
                    luts.Slice(Av1GrainScaling.Length, Av1GrainScaling.Length));
                Av1GrainScaling.Initialize(parameters.ChromaScalingFromLuma ? parameters.LumaPoints.Span : parameters.V.Points.Span,
                    luts.Slice(2 * Av1GrainScaling.Length, Av1GrainScaling.Length));
            }
            int grainMinimum = -(128 << (bitDepth - 8));
            int grainMaximum = -grainMinimum - 1;
            for (int row = 0, index = 0; row < height; row += BlockSize, index++)
            {
                token.ThrowIfCancellationRequested();
                if (parameters.Overlap && index != 0) { CopyTail(stripe, tail, planes); }
                FillStripe(parameters, index, width, grains, stripe, planes, grainMinimum, grainMaximum);
                WriteStripe(parameters, row, width, height, bitDepth, identityMatrix,
                    source, sourcePlanes, target, targetPlanes, luts, stripe, tail, planes, grainMinimum, grainMaximum, token);
            }
        }

        private static void ValidateLayout(PlaneLayout plane, int width, int height, int sampleBytes, int length)
        {
            plane.Validate(length);
            if (plane.RowBytes != width * sampleBytes || plane.Height != height || plane.Offset % sampleBytes != 0 || plane.Stride % sampleBytes != 0)
            {
                throw new ArgumentException("The film-grain plane layout does not match the sample geometry.");
            }
        }

        private static void CopyTail(ReadOnlySpan<short> stripe, Span<short> tail, ReadOnlySpan<Av1GrainPlane> planes)
        {
            foreach (Av1GrainPlane plane in planes)
            {
                int offset = plane.StripeOffset + (BlockSize >> plane.SubY) * plane.StripeStride;
                int length = (Overhang >> plane.SubY) * plane.StripeStride;
                stripe.Slice(offset, length).CopyTo(tail[plane.TailOffset..]);
            }
        }

        private static void FillStripe(Av1GrainParameters parameters, int stripeIndex, int width,
            ReadOnlySpan<short> grains, Span<short> stripe, ReadOnlySpan<Av1GrainPlane> planes, int minimum, int maximum)
        {
            int seed = parameters.Seed ^ (((stripeIndex * 37 + 178) & 255) << 8) ^ ((stripeIndex * 173 + 105) & 255);
            Av1GrainRandom random = new((ushort)seed);
            for (int block = 0; block < width; block += BlockSize)
            {
                int value = random.Next(8);
                foreach (Av1GrainPlane plane in planes)
                {
                    int blockWidth = (BlockSize + Overhang) >> plane.SubX;
                    int blockHeight = (BlockSize + Overhang) >> plane.SubY;
                    int x = 3 + ((3 + (value >> 4)) * 2 >> plane.SubX);
                    int y = 3 + ((3 + (value & 15)) * 2 >> plane.SubY);
                    for (int row = 0; row < blockHeight; row++)
                    {
                        int destination = plane.StripeOffset + row * plane.StripeStride + (block >> plane.SubX);
                        int source = plane.NoiseOffset + (y + row) * plane.NoiseStride + x;
                        for (int column = 0; column < blockWidth; column++)
                        {
                            int grain = grains[source + column];
                            if (parameters.Overlap && block != 0 && column < (Overhang >> plane.SubX))
                            {
                                grain = Blend(stripe[destination + column], grain, plane.SubX, column, minimum, maximum);
                            }
                            stripe[destination + column] = (short)grain;
                        }
                    }
                }
            }
        }

        private static void WriteStripe<T>(Av1GrainParameters parameters, int lumaRow, int width, int height,
            int bitDepth, bool identityMatrix, ReadOnlySpan<T> source, IReadOnlyList<PlaneLayout> sourcePlanes,
            Span<T> target, IReadOnlyList<PlaneLayout> targetPlanes, ReadOnlySpan<short> luts, ReadOnlySpan<short> stripe,
            ReadOnlySpan<short> tail, ReadOnlySpan<Av1GrainPlane> planes, int grainMinimum, int grainMaximum, CancellationToken token)
            where T : unmanaged, IBinaryInteger<T>
        {
            int sampleBytes = Unsafe.SizeOf<T>();
            int precisionShift = bitDepth - 8;
            int sampleMaximum = (1 << bitDepth) - 1;
            int minimum = parameters.RestrictedRange ? 16 << precisionShift : 0;
            int lumaMaximum = parameters.RestrictedRange ? 235 << precisionShift : sampleMaximum;
            int chromaMaximum = parameters.RestrictedRange ? (identityMatrix ? 235 : 240) << precisionShift : sampleMaximum;
            ReadOnlySpan<T> luma = source[(sourcePlanes[0].Offset / sampleBytes)..];
            int lumaStride = sourcePlanes[0].Stride / sampleBytes;
            for (int plane = 0; plane < planes.Length; plane++)
            {
                Av1GrainPlane geometry = planes[plane];
                int rowStart = lumaRow >> geometry.SubY;
                int planeWidth = (width + geometry.SubX) >> geometry.SubX;
                int planeHeight = (height + geometry.SubY) >> geometry.SubY;
                Av1GrainChannel channel = plane switch { 0 => default, 1 => parameters.U, 2 => parameters.V, _ => throw new InvalidOperationException() };
                bool active = plane == 0 ? !parameters.LumaPoints.IsEmpty : parameters.ChromaScalingFromLuma || !channel.Points.IsEmpty;
                ReadOnlySpan<short> lut = luts.Slice(plane * Av1GrainScaling.Length, Av1GrainScaling.Length);
                int rows = Math.Min(BlockSize >> geometry.SubY, planeHeight - rowStart);
                int maximum = plane == 0 ? lumaMaximum : chromaMaximum;
                for (int row = 0; row < rows; row++)
                {
                    token.ThrowIfCancellationRequested();
                    ReadOnlySpan<T> input = source.Slice((sourcePlanes[plane].Offset + (rowStart + row) * sourcePlanes[plane].Stride) / sampleBytes, planeWidth);
                    Span<T> output = target.Slice((targetPlanes[plane].Offset + (rowStart + row) * targetPlanes[plane].Stride) / sampleBytes, planeWidth);
                    if (!active) { input.CopyTo(output); continue; }
                    int lumaLocation = ((rowStart + row) << geometry.SubY) * lumaStride;
                    int stripeOffset = geometry.StripeOffset + row * geometry.StripeStride;
                    int tailOffset = geometry.TailOffset + row * geometry.StripeStride;
                    for (int x = 0; x < planeWidth; x++)
                    {
                        int original = int.CreateChecked(input[x]);
                        int merged = original;
                        if (plane != 0)
                        {
                            int lumaX = x << geometry.SubX;
                            int left = int.CreateChecked(luma[lumaLocation + lumaX]);
                            int right = int.CreateChecked(luma[lumaLocation + Math.Min(lumaX + geometry.SubX, width - 1)]);
                            int average = Av1GrainNoise.Round(left + right, 1);
                            merged = parameters.ChromaScalingFromLuma ? average : Math.Clamp(((average * channel.LumaMultiplier + original * channel.Multiplier) >> 6)
                                + (channel.Offset << precisionShift), 0, sampleMaximum);
                        }
                        int noise = stripe[stripeOffset + x];
                        if (parameters.Overlap && lumaRow != 0 && row < (Overhang >> geometry.SubY))
                        {
                            noise = Blend(tail[tailOffset + x], noise, geometry.SubY, row, grainMinimum, grainMaximum);
                        }
                        int value = original + Av1GrainNoise.Round(Av1GrainScaling.At(lut, merged, bitDepth) * noise, parameters.ScalingShift);
                        output[x] = T.CreateTruncating(Math.Clamp(value, minimum, maximum));
                    }
                }
            }
        }

        private static int Blend(int previous, int current, int subsampling, int coordinate, int minimum, int maximum)
        {
            int result = subsampling switch
            {
                0 => coordinate switch { 0 => previous * 27 + current * 17, 1 => previous * 17 + current * 27, _ => throw new ArgumentOutOfRangeException(nameof(coordinate)) },
                1 => previous * 23 + current * 22,
                _ => throw new ArgumentOutOfRangeException(nameof(subsampling))
            };
            return Math.Clamp(Av1GrainNoise.Round(result, 5), minimum, maximum);
        }
    }
}
