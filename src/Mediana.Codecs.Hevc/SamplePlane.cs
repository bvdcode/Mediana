// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Hevc
{
    /// <summary>
    /// Rents a component in its coded sample width and a four-sample availability map.
    /// </summary>
    /// <remarks>
    /// Rentals are exclusive to one picture, cleared before use and returned after rendering.
    /// Eight-bit components use bytes. Higher-precision components use unsigned words. Views borrow
    /// storage only within the picture lifetime. Availability follows complete TU writes.
    /// </remarks>
    internal class SamplePlane : IDisposable
    {
        private readonly byte[] bytes = Array.Empty<byte>();
        private readonly ushort[] words = Array.Empty<ushort>();
        private readonly bool[] available = Array.Empty<bool>();
        private readonly Memory<byte> borrowed;
        private bool frozen, availabilityReturned, disposed;

        public SamplePlane(int width, int height, int bitDepth) : this(width, height, bitDepth, Memory<byte>.Empty, true) { }

        /// <summary>Borrows pixel storage from the containing picture; this plane owns only its availability map.</summary>
        public SamplePlane(int width, int height, int bitDepth, Memory<byte> pixels) : this(width, height, bitDepth, pixels, false) { }

        private SamplePlane(int width, int height, int bitDepth, Memory<byte> pixels, bool rentPixels)
        {
            if ((width <= 0) || (height <= 0) || ((width % 4) != 0) || ((height % 4) != 0))
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }
            if (!HevcSamplePrecision.IsSupported(bitDepth))
            {
                throw new ArgumentOutOfRangeException(nameof(bitDepth));
            }
            Width = width;
            Height = height;
            BitDepth = bitDepth;
            int count = checked(width * height);
            borrowed = rentPixels ? Memory<byte>.Empty : pixels[..checked(count * ((bitDepth + 7) / 8))];
            bool initialized = false;
            try
            {
                if (rentPixels)
                {
                    if (bitDepth == 8)
                    {
                        bytes = DiscardingArrayPool<byte>.Shared.Rent(count);
                        bytes.AsSpan(0, count).Clear();
                    }
                    else
                    {
                        words = DiscardingArrayPool<ushort>.Shared.Rent(count);
                        words.AsSpan(0, count).Clear();
                    }
                }
                available = DiscardingArrayPool<bool>.Shared.Rent(count / 16);
                available.AsSpan(0, count / 16).Clear();
                initialized = true;
            }
            finally
            {
                if (!initialized)
                {
                    Dispose();
                }
            }
        }

        public int Width { get; }
        public int Height { get; }
        public int BitDepth { get; }
        public int Stride => Width;

        public void ReadPcm(BitReader reader, int x, int y, int width, int height, int sampleDepth)
        {
            int shift = BitDepth - sampleDepth;
            if (BitDepth == 8)
            {
                ReadPcm<byte, ByteSampleFormat>(reader, ByteView, x, y, width, height, sampleDepth, shift);
            }
            else
            {
                ReadPcm<ushort, WordSampleFormat>(reader, WordView, x, y, width, height, sampleDepth, shift);
            }
            MarkAvailable(x, y, width, height);
        }

        private static void ReadPcm<TSample, TFormat>(BitReader reader, SamplePlaneView<TSample> plane,
            int x, int y, int width, int height, int sampleDepth, int shift)
            where TSample : unmanaged where TFormat : struct, ISampleFormat<TSample>
        {
            TFormat format = default;
            for (int row = y; row < y + height; row++)
            {
                Span<TSample> target = plane.Row(row).Slice(x, width);
                for (int column = 0; column < target.Length; column++)
                {
                    target[column] = format.Write(reader.Read(sampleDepth) << shift);
                }
            }
        }

        public SamplePlaneView<byte> ByteView
        {
            get
            {
                ThrowIfDisposed();
                if (BitDepth != 8)
                {
                    throw new InvalidOperationException("The component does not use byte samples.");
                }
                ThrowIfFrozen();
                return new SamplePlaneView<byte>(borrowed.IsEmpty ? bytes.AsSpan() : borrowed.Span, Width, Height);
            }
        }

        public SamplePlaneView<ushort> WordView
        {
            get
            {
                ThrowIfDisposed();
                if (BitDepth == 8)
                {
                    throw new InvalidOperationException("The component does not use word samples.");
                }
                ThrowIfFrozen();
                return new SamplePlaneView<ushort>(borrowed.IsEmpty ? words.AsSpan() : MemoryMarshal.Cast<byte, ushort>(borrowed.Span), Width, Height);
            }
        }

        public ReadOnlySamplePlaneView<byte> ReadByteView
        {
            get
            {
                ThrowIfDisposed();
                if (BitDepth != 8) { throw new InvalidOperationException("The component does not use byte samples."); }
                return new(borrowed.IsEmpty ? bytes.AsSpan() : borrowed.Span, Width, Height);
            }
        }

        public ReadOnlySamplePlaneView<ushort> ReadWordView
        {
            get
            {
                ThrowIfDisposed();
                if (BitDepth == 8) { throw new InvalidOperationException("The component does not use word samples."); }
                return new(borrowed.IsEmpty ? words.AsSpan() : MemoryMarshal.Cast<byte, ushort>(borrowed.Span), Width, Height);
            }
        }

        public void Freeze()
        {
            ThrowIfDisposed();
            if (frozen) { return; }
            DiscardingArrayPool<bool>.Shared.Return(available);
            availabilityReturned = true;
            frozen = true;
        }

        public int Neighbour(int x, int y)
        {
            ThrowIfDisposed();
            ThrowIfFrozen();
            if ((x < 0) || (y < 0) || (x >= Width) || (y >= Height) || !available[((y / 4) * (Width / 4)) + (x / 4)])
            {
                return -1;
            }
            int index = (y * Stride) + x;
            if (!borrowed.IsEmpty)
            {
                return BitDepth == 8 ? borrowed.Span[index] : MemoryMarshal.Cast<byte, ushort>(borrowed.Span)[index];
            }
            return BitDepth == 8 ? bytes[index] : words[index];
        }

        public bool ReadIntraReferences(int x, int y, Span<int> top, Span<int> left, uint topGroups, uint leftGroups,
            bool cornerAllowed)
        {
            ThrowIfDisposed();
            ThrowIfFrozen();
            int corner = cornerAllowed ? Neighbour(x - 1, y - 1) : -1;
            top[0] = left[0] = corner;
            bool topAvailable;
            bool leftAvailable;
            if (BitDepth == 8)
            {
                ReadOnlySpan<byte> samples = ReadByteView.Samples;
                topAvailable = ReadBorder<byte, ByteSampleFormat>(samples, x, y - 1, top[1..], topGroups, horizontal: true);
                leftAvailable = ReadBorder<byte, ByteSampleFormat>(samples, x - 1, y, left[1..], leftGroups, horizontal: false);
            }
            else
            {
                ReadOnlySpan<ushort> samples = ReadWordView.Samples;
                topAvailable = ReadBorder<ushort, WordSampleFormat>(samples, x, y - 1, top[1..], topGroups, horizontal: true);
                leftAvailable = ReadBorder<ushort, WordSampleFormat>(samples, x - 1, y, left[1..], leftGroups, horizontal: false);
            }
            return corner >= 0 && topAvailable && leftAvailable;
        }

        private bool ReadBorder<TSample, TFormat>(ReadOnlySpan<TSample> samples, int x, int y, Span<int> target,
            uint allowedGroups, bool horizontal) where TSample : unmanaged where TFormat : struct, ISampleFormat<TSample>
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            {
                target.Fill(-1);
                return false;
            }

            int boundedLength = Math.Min(target.Length, horizontal ? Width - x : Height - y);
            int step = horizontal ? 1 : Stride;
            int cellStep = horizontal ? 1 : Width / 4;
            int start = y * Stride + x;
            int cell = (y / 4) * (Width / 4) + x / 4;
            bool allAvailable = boundedLength == target.Length;
            TFormat format = default;
            for (int offset = 0; offset < boundedLength; offset += 4)
            {
                Span<int> destination = target.Slice(offset, 4);
                if ((allowedGroups & 1) != 0 && available[cell])
                {
                    int index = start + offset * step;
                    destination[0] = format.Read(samples[index]);
                    destination[1] = format.Read(samples[index + step]);
                    destination[2] = format.Read(samples[index + 2 * step]);
                    destination[3] = format.Read(samples[index + 3 * step]);
                }
                else
                {
                    destination.Fill(-1);
                    allAvailable = false;
                }
                allowedGroups >>= 1;
                cell += cellStep;
            }
            target[boundedLength..].Fill(-1);
            return allAvailable;
        }

        public void Store(int x, int y, int size, ReadOnlySpan<int> prediction, ReadOnlySpan<int> residual)
        {
            ThrowIfDisposed();
            if (BitDepth == 8)
            {
                Store<byte, ByteSampleFormat>(ByteView, x, y, size, prediction, residual);
            }
            else
            {
                Store<ushort, WordSampleFormat>(WordView, x, y, size, prediction, residual);
            }
            MarkAvailable(x, y, size, size);
        }

        public void MarkAvailable(int x, int y, int width, int height)
        {
            ThrowIfDisposed(); ThrowIfFrozen();
            if (x < 0 || y < 0 || width <= 0 || height <= 0 || x > Width - width || y > Height - height ||
                ((x | y | width | height) & 3) != 0) { throw new ArgumentOutOfRangeException(nameof(width)); }
            for (int row = y / 4; row < ((y + height) / 4); row++)
            {
                available.AsSpan((row * (Width / 4)) + (x / 4), width / 4).Fill(true);
            }
        }

        public void AddResidual(int x, int y, int size, ReadOnlySpan<int> residual)
        {
            ThrowIfDisposed();
            if (BitDepth == 8)
            {
                AddResidual<byte, ByteSampleFormat>(ByteView, x, y, size, residual);
            }
            else
            {
                AddResidual<ushort, WordSampleFormat>(WordView, x, y, size, residual);
            }
            MarkAvailable(x, y, size, size);
        }

        private void AddResidual<TSample, TFormat>(SamplePlaneView<TSample> plane, int x, int y, int size, ReadOnlySpan<int> residual)
            where TSample : unmanaged where TFormat : struct, ISampleFormat<TSample>
        {
            int maximum = (1 << BitDepth) - 1;
            for (int row = 0; row < size; row++)
            {
                Span<TSample> output = plane.Row(y + row).Slice(x, size);
                for (int column = 0; column < size; column++)
                {
                    int sample = Math.Clamp(default(TFormat).Read(output[column]) + residual[row * size + column], 0, maximum);
                    output[column] = default(TFormat).Write(sample);
                }
            }
        }

        private void Store<TSample, TFormat>(SamplePlaneView<TSample> plane, int x, int y, int size,
            ReadOnlySpan<int> prediction, ReadOnlySpan<int> residual)
            where TSample : unmanaged
            where TFormat : struct, ISampleFormat<TSample>
        {
            int maximum = (1 << BitDepth) - 1;
            if (Vector128.IsHardwareAccelerated && (size & 3) == 0)
            {
                StoreVector(plane, x, y, size, prediction, residual, maximum);
                return;
            }
            for (int row = 0; row < size; row++)
            {
                Span<TSample> destination = plane.Row(y + row).Slice(x, size);
                for (int column = 0; column < size; column++)
                {
                    int index = (row * size) + column;
                    int sample = Math.Max(0, Math.Min(maximum, prediction[index] + residual[index]));
                    destination[column] = default(TFormat).Write(sample);
                }
            }
        }

        private static void StoreVector<TSample>(SamplePlaneView<TSample> plane, int x, int y, int size,
            ReadOnlySpan<int> prediction, ReadOnlySpan<int> residual, int maximum) where TSample : unmanaged
        {
            int samples = checked(size * size);
            ref int source = ref MemoryMarshal.GetReference(prediction[..samples]);
            ref int correction = ref MemoryMarshal.GetReference(residual[..samples]);
            Vector128<int> cap = Vector128.Create(maximum);
            for (int row = 0; row < size; row++)
            {
                ref TSample destination = ref MemoryMarshal.GetReference(plane.Row(y + row).Slice(x, size));
                for (int column = 0; column < size; column += Vector128<int>.Count)
                {
                    nuint index = (nuint)(row * size + column);
                    Vector128<int> values = Vector128.LoadUnsafe(ref source, index) + Vector128.LoadUnsafe(ref correction, index);
                    ref TSample output = ref Unsafe.Add(ref destination, column);
                    if (typeof(TSample) == typeof(byte))
                    {
                        uint packed = PackBytes(values).AsUInt32().ToScalar();
                        Unsafe.WriteUnaligned(ref Unsafe.As<TSample, byte>(ref output), packed);
                    }
                    else
                    {
                        Vector128<uint> clipped = Vector128.Clamp(values, Vector128<int>.Zero, cap).AsUInt32();
                        Vector128.Narrow(clipped, Vector128<uint>.Zero).GetLower().StoreUnsafe(ref Unsafe.As<TSample, ushort>(ref output));
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<byte> PackBytes(Vector128<int> values)
        {
            if (Sse2.IsSupported)
            {
                Vector128<short> words = Sse2.PackSignedSaturate(values, Vector128<int>.Zero);
                return Sse2.PackUnsignedSaturate(words, Vector128<short>.Zero);
            }

            Vector128<uint> clipped = Vector128.Clamp(values, Vector128<int>.Zero, Vector128.Create(255)).AsUInt32();
            Vector128<ushort> packed = Vector128.Narrow(clipped, Vector128<uint>.Zero);
            return Vector128.Narrow(packed, Vector128<ushort>.Zero);
        }

        public void Dispose()
        {
            if (!disposed)
            {
                disposed = true;
                if (bytes.Length != 0)
                {
                    DiscardingArrayPool<byte>.Shared.Return(bytes);
                }
                if (words.Length != 0)
                {
                    DiscardingArrayPool<ushort>.Shared.Return(words);
                }
                if (available.Length != 0 && !availabilityReturned)
                {
                    DiscardingArrayPool<bool>.Shared.Return(available);
                }
            }
        }

        private void ThrowIfFrozen()
        {
            if (frozen) { throw new InvalidOperationException("Published HEVC samples cannot be modified or used for intra availability."); }
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(SamplePlane), "Sample storage has been returned to its pool.");
            }
        }
    }
}
