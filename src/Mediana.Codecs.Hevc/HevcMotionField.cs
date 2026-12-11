// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;

namespace Mediana.Codecs.Hevc
{
    /// <summary>Stores current four-sample motion cells or immutable sixteen-sample temporal cells.</summary>
    internal class HevcMotionField : IDisposable
    {
        private const int CurrentCellShift = 2;
        private const int TemporalCellShift = 4;
        private readonly WritableMediaBuffer storage;
        private readonly int cellShift, columns;
        private bool disposed;

        public HevcMotionField(int width, int height, MediaBufferAllocator allocator) : this(width, height, CurrentCellShift, allocator) { }

        private HevcMotionField(int width, int height, int cellShift, MediaBufferAllocator allocator)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            ArgumentNullException.ThrowIfNull(allocator);
            Width = width; Height = height; this.cellShift = cellShift;
            columns = ((width - 1) >> cellShift) + 1;
            int rows = ((height - 1) >> cellShift) + 1;
            storage = allocator.Allocate(checked(columns * rows * Unsafe.SizeOf<HevcMotionSample>()));
        }

        public int Width { get; }
        public int Height { get; }

        public void Reset()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (cellShift != CurrentCellShift) { throw new InvalidOperationException("Temporal motion fields are immutable."); }
            storage.Memory.Span.Clear();
        }

        public HevcMotionSample Get(int x, int y)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if ((uint)x >= Width || (uint)y >= Height) { return default; }
            return MemoryMarshal.Cast<byte, HevcMotionSample>(storage.Span)[(y >> cellShift) * columns + (x >> cellShift)];
        }

        public void Set(int x, int y, int width, int height, HevcMotionSample value)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (cellShift != CurrentCellShift) { throw new InvalidOperationException("Temporal motion fields are immutable."); }
            if (x < 0 || y < 0 || width <= 0 || height <= 0 || x > Width - width || y > Height - height ||
                ((x | y | width | height) & 3) != 0) { throw new ArgumentOutOfRangeException(nameof(width)); }
            value = value with { Flags = (byte)(value.Flags | HevcMotionSample.Available) };
            Span<HevcMotionSample> cells = MemoryMarshal.Cast<byte, HevcMotionSample>(storage.Memory.Span);
            for (int row = y / 4; row < (y + height) / 4; row++)
            { cells.Slice(row * columns + x / 4, width / 4).Fill(value); }
        }

        public HevcMotionField Compact(MediaBufferAllocator allocator)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (cellShift != CurrentCellShift) { throw new InvalidOperationException("A temporal motion field is already compact."); }
            HevcMotionField result = new(Width, Height, TemporalCellShift, allocator);
            bool completed = false;
            try
            {
                ReadOnlySpan<HevcMotionSample> source = MemoryMarshal.Cast<byte, HevcMotionSample>(storage.Span);
                Span<HevcMotionSample> destination = MemoryMarshal.Cast<byte, HevcMotionSample>(result.storage.Span);
                const int cellStep = 1 << (TemporalCellShift - CurrentCellShift);
                int rows = destination.Length / result.columns;
                for (int y = 0; y < rows; y++)
                {
                    int sourceRow = y * cellStep * columns;
                    int destinationRow = y * result.columns;
                    for (int x = 0; x < result.columns; x++)
                    {
                        destination[destinationRow + x] = source[sourceRow + x * cellStep];
                    }
                }
                completed = true; return result;
            }
            finally { if (!completed) { result.Dispose(); } }
        }

        public void Dispose()
        {
            if (disposed) { return; }
            storage.Dispose(); disposed = true;
        }
    }
}
