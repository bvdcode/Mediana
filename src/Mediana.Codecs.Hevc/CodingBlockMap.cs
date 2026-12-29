// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Buffers;

namespace Mediana.Codecs.Hevc
{
    /// <summary>
    /// Stores slice-local coding metadata in four-luma-sample cells without picture padding.
    /// </summary>
    /// <remarks>
    /// Rentals belong to one picture and remain live until all reconstruction workers
    /// and in-loop filters finish. Every logical cell is initialized before reuse.
    /// </remarks>
    internal class CodingBlockMap : IDisposable
    {
        private const sbyte UnavailableQp = sbyte.MinValue;
        private readonly ArrayPool<byte> metadataPool;
        private readonly ArrayPool<sbyte> quantizerPool;
        private readonly ArrayPool<bool> loopFilterPool;
        private readonly byte[] modes = Array.Empty<byte>();
        private readonly byte[] depths = Array.Empty<byte>();
        private readonly sbyte[] quantizers = Array.Empty<sbyte>();
        private readonly byte[] boundaries = Array.Empty<byte>();
        private readonly bool[] loopFilterDisabled = Array.Empty<bool>();
        private bool disposed;

        public CodingBlockMap(int width, int height, PicturePartitions? partitions = null)
            : this(width, height, DiscardingArrayPool<byte>.Shared, DiscardingArrayPool<sbyte>.Shared,
                DiscardingArrayPool<bool>.Shared)
        {
            Partitions = partitions;
        }

        internal CodingBlockMap(int width, int height, ArrayPool<byte> metadataPool,
            ArrayPool<sbyte> quantizerPool, ArrayPool<bool> loopFilterPool)
        {
            this.metadataPool = metadataPool ?? throw new ArgumentNullException(nameof(metadataPool));
            this.quantizerPool = quantizerPool ?? throw new ArgumentNullException(nameof(quantizerPool));
            this.loopFilterPool = loopFilterPool ?? throw new ArgumentNullException(nameof(loopFilterPool));
            Width = width / 4;
            Height = height / 4;
            int count = checked(Width * Height);
            bool initialized = false;
            try
            {
                modes = metadataPool.Rent(count);
                depths = metadataPool.Rent(count);
                quantizers = quantizerPool.Rent(count);
                boundaries = metadataPool.Rent(count);
                loopFilterDisabled = loopFilterPool.Rent(count);
                modes.AsSpan(0, count).Fill(byte.MaxValue);
                depths.AsSpan(0, count).Fill(byte.MaxValue);
                quantizers.AsSpan(0, count).Fill(UnavailableQp);
                boundaries.AsSpan(0, count).Clear();
                loopFilterDisabled.AsSpan(0, count).Clear();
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

        public PicturePartitions? Partitions { get; }
        public int Width { get; }
        public int Height { get; }
        public int Mode(int x, int y)
        {
            ThrowIfDisposed();
            return Inside(x, y) && (modes[Index(x, y)] != byte.MaxValue) ? modes[Index(x, y)] : 1;
        }

        public int Depth(int x, int y)
        {
            ThrowIfDisposed();
            return Inside(x, y) && (depths[Index(x, y)] != byte.MaxValue) ? depths[Index(x, y)] & 15 : -1;
        }

        public bool IsIntra(int x, int y)
        {
            ThrowIfDisposed();
            return Inside(x, y) && depths[Index(x, y)] != byte.MaxValue && (depths[Index(x, y)] & 128) == 0;
        }

        public bool IsSkipped(int x, int y)
        {
            ThrowIfDisposed();
            return Inside(x, y) && depths[Index(x, y)] != byte.MaxValue && (depths[Index(x, y)] & 64) != 0;
        }

        public bool HasLumaResidual(int x, int y)
        {
            ThrowIfDisposed();
            return (boundaries[Index(x, y)] & 16) != 0;
        }

        public bool TransformBoundary(int x, int y, bool vertical)
        {
            ThrowIfDisposed();
            return (boundaries[Index(x, y)] & (vertical ? 4 : 8)) != 0;
        }

        public int Qp(int x, int y)
        {
            ThrowIfDisposed();
            if (!Inside(x, y))
            {
                return int.MinValue;
            }

            int qp = quantizers[Index(x, y)];
            return qp == UnavailableQp ? int.MinValue : qp;
        }
        public bool LoopFilterDisabled(int x, int y)
        {
            ThrowIfDisposed();
            return loopFilterDisabled[Index(x, y)];
        }

        public ReadOnlySpan<bool> LoopFilterDisabledRow(int y)
        {
            ThrowIfDisposed();
            ArgumentOutOfRangeException.ThrowIfNegative(y);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y / 4, Height);
            return loopFilterDisabled.AsSpan((y / 4) * Width, Width);
        }

        public bool Boundary(int x, int y, bool vertical)
        {
            ThrowIfDisposed();
            return (boundaries[Index(x, y)] & (vertical ? 1 : 2)) != 0;
        }

        public void SetCodingUnit(int x, int y, int size, int depth, bool disableLoopFilter)
        {
            ThrowIfDisposed();
            for (int row = y / 4; row < ((y + size) / 4); row++)
            {
                depths.AsSpan((row * Width) + (x / 4), size / 4).Fill((byte)depth);
                loopFilterDisabled.AsSpan((row * Width) + (x / 4), size / 4).Fill(disableLoopFilter);
            }

            MarkTransform(x, y, size);
        }

        public void SetMode(int x, int y, int size, int mode)
        {
            ThrowIfDisposed();
            for (int row = y / 4; row < ((y + size) / 4); row++)
            {
                modes.AsSpan((row * Width) + (x / 4), size / 4).Fill((byte)mode);
            }
        }

        public void SetInter(int x, int y, int size, bool skipped)
        {
            ThrowIfDisposed();
            byte flags = (byte)(128 | (skipped ? 64 : 0));
            for (int row = y / 4; row < (y + size) / 4; row++)
            {
                Span<byte> cells = depths.AsSpan(row * Width + x / 4, size / 4);
                for (int column = 0; column < cells.Length; column++) { cells[column] |= flags; }
            }
        }

        public void MarkLumaResidual(int x, int y, int size)
        {
            ThrowIfDisposed();
            for (int row = y / 4; row < (y + size) / 4; row++)
            {
                Span<byte> cells = boundaries.AsSpan(row * Width + x / 4, size / 4);
                for (int column = 0; column < cells.Length; column++) { cells[column] |= 16; }
            }
        }

        public void MarkPrediction(int x, int y, int width, int height)
        {
            ThrowIfDisposed();
            for (int i = 0; i < height; i += 4) { boundaries[Index(x, y + i)] |= 1; }
            for (int i = 0; i < width; i += 4) { boundaries[Index(x + i, y)] |= 2; }
        }

        public void SetQp(int x, int y, int width, int height, int qp)
        {
            ThrowIfDisposed();
            if ((qp <= UnavailableQp) || (qp > sbyte.MaxValue))
            {
                throw new ArgumentOutOfRangeException(nameof(qp));
            }

            for (int row = y / 4; row < ((y + height) / 4); row++)
            {
                quantizers.AsSpan((row * Width) + (x / 4), width / 4).Fill((sbyte)qp);
            }
        }

        public void MarkTransform(int x, int y, int size)
        {
            ThrowIfDisposed();
            for (int i = 0; i < size; i += 4)
            {
                boundaries[Index(x, y + i)] |= 5;
                boundaries[Index(x + i, y)] |= 10;
            }
        }

        public void Dispose()
        {
            if (!disposed)
            {
                disposed = true;
                Return(metadataPool, modes);
                Return(metadataPool, depths);
                Return(quantizerPool, quantizers);
                Return(metadataPool, boundaries);
                Return(loopFilterPool, loopFilterDisabled);
            }
        }

        private static void Return<T>(ArrayPool<T> pool, T[] buffer)
        {
            if (buffer.Length > 0)
            {
                pool.Return(buffer);
            }
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(CodingBlockMap), "Coding metadata has been returned to its pools.");
            }
        }

        private bool Inside(int x, int y) => (x >= 0) && (y >= 0) && (x < (Width * 4)) && (y < (Height * 4));
        private int Index(int x, int y) => ((y / 4) * Width) + (x / 4);
    }
}
