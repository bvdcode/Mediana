// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal partial class H264TemporalQuantization : IDisposable
    {
        private const int FutureFrames = 6;
        private const int SampleBlockWidth = 4;
        private const int KeyFrameAdjustment = 2;
        private const int PredictionScale = 128;
        private const int AppearanceScale = 256;
        private const int MinimumAppearanceActivity = 64;
        private const int WeakPrediction = 48;
        private const int ImportanceStep = 48;
        private const int QuantizerStep = 2;
        private readonly int columns;
        private readonly int rows;
        private readonly int blocks;
        private readonly WritableMediaBuffer storage;
        private readonly H264TemporalQuantizationFrame[] frames = new H264TemporalQuantizationFrame[Capacity];
        private readonly Memory<byte> work;
        private int head;

        public const int Capacity = FutureFrames + 1;
        public int Count { get; private set; }
        public MediaTimestamp OpeningTime => At(0).Frame!.Timestamp!.Value;

        internal VideoFrame Peek(int index)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            return At(index).Frame!;
        }

        public H264TemporalQuantization(int columns, int rows, MediaBufferAllocator allocator)
        {
            this.columns = columns;
            this.rows = rows;
            blocks = checked(columns * rows);
            int slotBytes = blocks * 20;
            int slotStorageBytes = slotBytes * Capacity;
            storage = allocator.Allocate(slotStorageBytes + blocks * (2 * sizeof(int) + 1));
            Memory<byte> data = storage.Memory;
            for (int i = 0; i < frames.Length; i++)
            {
                frames[i] = new(data.Slice(i * slotBytes, slotBytes), blocks);
            }
            work = data[slotStorageBytes..];
        }

        public static int KeyFrameQuantizer(int quantizer) => Math.Max(0, quantizer - KeyFrameAdjustment);

        public void Add(VideoFrame input, CancellationToken token)
        {
            H264TemporalQuantizationFrame next = At(Count);
            H264TemporalQuantizationFrame? previous = Count == 0 ? null : At(Count - 1);
            ReduceLuma(input, next.Samples, token);
            Classify(next, previous, token);
            next.Frame = input.Retain();
            Count++;
        }

        public ReadOnlySpan<sbyte> SelectOffsets(MediaTimestamp keyFrame, TimeSpan keyFrameInterval, CancellationToken token)
        {
            int length = 1;
            TimeBase clock = keyFrame.TimeBase;
            for (; length < Count; length++)
            {
                MediaTimestamp next = At(length).Frame!.Timestamp!.Value.Rescale(clock, TimestampRounding.TowardZero);
                Int128 elapsed = (Int128)next.Value - keyFrame.Value;
                if (elapsed * clock.Numerator * TimeSpan.TicksPerSecond >= (Int128)keyFrameInterval.Ticks * clock.Denominator)
                {
                    break;
                }
            }
            if (length == 1)
            {
                return [];
            }

            Span<int> current = MemoryMarshal.Cast<byte, int>(work.Span[..(blocks * sizeof(int))]);
            Span<int> previous = MemoryMarshal.Cast<byte, int>(work.Span.Slice(blocks * sizeof(int), blocks * sizeof(int)));
            current.Clear();
            for (int i = length - 1; i > 0; i--)
            {
                TransferPredictionCost(At(i), current, previous, token);
                Span<int> swap = current;
                current = previous;
                previous = swap;
            }

            H264TemporalQuantizationFrame frame = At(0);
            Span<sbyte> offsets = MemoryMarshal.Cast<byte, sbyte>(work.Span[(2 * blocks * sizeof(int))..]);
            ReadOnlySpan<ushort> intraCost = frame.IntraCost;
            ReadOnlySpan<byte> gain = frame.PredictionGain;
            int appearanceAdjustment = SelectAppearanceAdjustment(frame, keyFrame, length);
            bool any = false;
            for (int i = 0; i < offsets.Length; i++)
            {
                int relativeCost = current[i] * PredictionScale / Math.Max(32, (int)intraCost[i]);
                int importance = Math.Min(3, BitOperations.Log2((uint)(1 + relativeCost / ImportanceStep)));
                int adjustment = importance * QuantizerStep;
                if (appearanceAdjustment > adjustment && intraCost[i] >= MinimumAppearanceActivity && gain[i] < WeakPrediction)
                {
                    adjustment = appearanceAdjustment;
                }
                offsets[i] = (sbyte)-adjustment;
                any |= adjustment != 0;
            }
            return any ? offsets : [];
        }

        public VideoFrame Take()
        {
            H264TemporalQuantizationFrame frame = frames[head];
            VideoFrame value = frame.Frame!;
            frame.Frame = null;
            head = (head + 1) % Capacity;
            Count--;
            return value;
        }

        private H264TemporalQuantizationFrame At(int index) => frames[(head + index) % Capacity];

        private int SelectAppearanceAdjustment(H264TemporalQuantizationFrame frame, MediaTimestamp keyFrame, int length)
        {
            if (OpeningTime.Rescale(keyFrame.TimeBase, TimestampRounding.TowardZero) == keyFrame)
            {
                return 0;
            }
            int neighbour = frame.PreviousAppearance;
            if (frame.PreviousTimestamp?.Rescale(keyFrame.TimeBase, TimestampRounding.TowardZero) == keyFrame)
            {
                neighbour = At(1).Appearance;
            }
            for (int i = 1; i < length; i++)
            {
                neighbour = Math.Min(neighbour, At(i).Appearance);
            }
            if (frame.Appearance >= neighbour + Math.Max(AppearanceScale / 16, neighbour / 3))
            {
                return 2;
            }
            return neighbour < AppearanceScale / 2 ? 1 : 0;
        }

        private void ReduceLuma(VideoFrame source, Span<byte> samples, CancellationToken token)
        {
            int visibleWidth = source.Format.Width;
            int visibleHeight = source.Format.Height;
            int reducedWidth = columns * SampleBlockWidth;
            int reducedHeight = rows * SampleBlockWidth;
            int fullColumns = visibleWidth / SampleBlockWidth;
            for (int y = 0; y < reducedHeight; y++)
            {
                token.ThrowIfCancellationRequested();
                int sourceRow = SampleBlockWidth * y;
                ReadOnlySpan<byte> top = source.GetRow(0, Math.Min(visibleHeight - 1, sourceRow + 1));
                ReadOnlySpan<byte> bottom = source.GetRow(0, Math.Min(visibleHeight - 1, sourceRow + 3));
                Span<byte> target = samples.Slice(y * reducedWidth, reducedWidth);
                int x = 0;
                if (Vector128.IsHardwareAccelerated)
                {
                    for (; x <= fullColumns - 4; x += 4)
                    {
                        Unsafe.WriteUnaligned(ref target[x], ReduceFour(top, bottom, x * SampleBlockWidth));
                    }
                }
                for (; x < fullColumns; x++)
                {
                    int column = SampleBlockWidth * x;
                    target[x] = (byte)((top[column + 1] + top[column + 3] + bottom[column + 1] + bottom[column + 3] + 2) >> 2);
                }
                for (; x < reducedWidth; x++)
                {
                    int left = Math.Min(visibleWidth - 1, SampleBlockWidth * x + 1);
                    int right = Math.Min(visibleWidth - 1, SampleBlockWidth * x + 3);
                    target[x] = (byte)((top[left] + top[right] + bottom[left] + bottom[right] + 2) >> 2);
                }
            }
        }

        private void Classify(H264TemporalQuantizationFrame current, H264TemporalQuantizationFrame? previous, CancellationToken token)
        {
            ReadOnlySpan<byte> samples = current.Samples;
            ReadOnlySpan<byte> prior = previous is null ? [] : previous.Samples;
            Span<ushort> intraCost = current.IntraCost;
            Span<byte> gain = current.PredictionGain;
            int stride = columns * SampleBlockWidth;
            bool hasPrevious = !prior.IsEmpty;
            if (!hasPrevious)
            {
                prior = samples;
            }
            int active = 0;
            int weak = 0;
            int address = 0;
            for (int y = 0; y < rows; y++)
            {
                token.ThrowIfCancellationRequested();
                int offset = y * stride * SampleBlockWidth;
                int x = 0;
                if (Vector128.IsHardwareAccelerated)
                {
                    for (; x <= columns - 4; x += 4, offset += 16, address += 4)
                    {
                        ClassifyFour(samples, prior, offset, stride, out Vector128<uint> intra, out Vector128<uint> error);
                        for (int lane = 0; lane < 4; lane++)
                        {
                            StoreClassification(intraCost, gain, address + lane, (int)intra.GetElement(lane),
                                (int)error.GetElement(lane), ref active, ref weak);
                        }
                    }
                }
                for (; x < columns; x++, offset += SampleBlockWidth, address++)
                {
                    ClassifyOne(samples, prior, offset, stride, out int intra, out int error);
                    StoreClassification(intraCost, gain, address, intra, error, ref active, ref weak);
                }
            }
            if (!hasPrevious)
            {
                gain.Clear();
            }
            current.Appearance = hasPrevious ? weak * AppearanceScale / Math.Max(active, 1) : 0;
            current.PreviousAppearance = previous?.Appearance ?? 0;
            current.PreviousTimestamp = previous?.Frame?.Timestamp;
        }

        private static void TransferPredictionCost(H264TemporalQuantizationFrame frame,
            ReadOnlySpan<int> current, Span<int> previous, CancellationToken token)
        {
            ReadOnlySpan<ushort> intra = frame.IntraCost;
            ReadOnlySpan<byte> gain = frame.PredictionGain;
            for (int i = 0; i < previous.Length; i++)
            {
                if ((i & 127) == 0) { token.ThrowIfCancellationRequested(); }
                previous[i] = (gain[i] * (intra[i] + current[i]) + PredictionScale / 2) / PredictionScale;
            }
        }

        public void Dispose()
        {
            try { MediaResourceCleanup.DisposeAll(RetainedFrames()); }
            finally
            {
                storage.Dispose();
                GC.SuppressFinalize(this);
            }
        }

        private IEnumerable<IDisposable> RetainedFrames()
        {
            while (Count != 0)
            {
                yield return Take();
            }
        }
    }
}
