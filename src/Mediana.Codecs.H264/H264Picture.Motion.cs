// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        public Span<byte> ReferenceIndices(H264ReferenceList list) => Metadata.Slice(MotionOffset(list), lumaBlocks);
        public Span<int> MotionX(H264ReferenceList list) => WideMotionComponents(list)[..lumaBlocks];
        public Span<int> MotionY(H264ReferenceList list) => WideMotionComponents(list)[lumaBlocks..];

        public H264StoredMotion MotionVectors(H264ReferenceList list) =>
            new(MotionStorage(list)[lumaBlocks..], lumaBlocks, motionComponentBytes == sizeof(int));

        public H264MotionSample MotionAt(H264ReferenceList list, int x, int y)
        {
            Span<byte> motion = MotionStorage(list);
            ReadOnlySpan<byte> modes = lumaModes.Span;
            if (!IsInCurrentSlice(x, y))
            {
                return new H264MotionSample(false, -1, 0, 0);
            }
            return ReadMotion(motion, modes, BlockIndex(0, x, y));
        }

        public H264MotionSample NeighbourMotionAt(H264ReferenceList list, int currentX, int currentY, int x, int y)
        {
            return NeighbourMotionAt(list, LocateMotion(currentX, currentY, x, y));
        }

        internal H264MotionSample NeighbourMotionAt(H264ReferenceList list, H264MotionLocation location)
        {
            if (!location.Available)
            {
                ObjectDisposedException.ThrowIf(metadata.IsEmpty, this);
                return new H264MotionSample(false, -1, 0, 0);
            }

            int index = BlockIndex(0, location.X, location.Y);
            return location.Scale(ReadMotion(MotionStorage(list), lumaModes.Span, index));
        }

        internal (H264MotionSample L0, H264MotionSample L1) NeighbourMotionPair(int currentX, int currentY, int x, int y)
        {
            H264MotionLocation location = LocateMotion(currentX, currentY, x, y);
            if (!location.Available)
            {
                ObjectDisposedException.ThrowIf(metadata.IsEmpty, this);
                return (new H264MotionSample(false, -1, 0, 0), new H264MotionSample(false, -1, 0, 0));
            }

            int index = BlockIndex(0, location.X, location.Y);
            ReadOnlySpan<byte> modes = lumaModes.Span;
            H264MotionSample past = ReadMotion(MotionStorage(H264ReferenceList.L0), modes, index);
            H264MotionSample future = ReadMotion(MotionStorage(H264ReferenceList.L1), modes, index);
            return (location.Scale(past), location.Scale(future));
        }

        internal H264MotionLocation LocateMotion(int currentX, int currentY, int x, int y)
        {
            if (!Layout.MacroblockAdaptiveFrameField)
            {
                return IsInCurrentSlice(x, y) ? new(x, y, Layout.IsField, Layout.IsField) : H264MotionLocation.Unavailable;
            }
            int current = Grid.Address(currentX, currentY);
            bool field = Grid.IsField(current);
            int localX = x - (currentX & ~15);
            int localY = y - (currentY & ~15);
            if ((uint)(localX | localY) < 16)
            {
                return new(x, y, field, field);
            }
            if (Grid.Neighbour(current, localX, localY, 16, 16, FirstMacroblock, field, SliceOwners, out bool neighbourField)
                is not H264NeighbourLocation neighbour)
            {
                return H264MotionLocation.Unavailable;
            }
            int row = Grid.NeighbourRowOffset(current, neighbour.Address, localX >> 4);
            return new(x, (currentY & ~15) + 16 * row + neighbour.Y, field, neighbourField);
        }

        internal H264RasterMotion ReadRasterMotion()
        {
            ReadOnlySpan<byte> state = MotionStorage(H264ReferenceList.L0);
            return new(Width, Height, FirstMacroblock, lumaModes.Span, state[..lumaBlocks],
                new H264StoredMotion(state[lumaBlocks..], lumaBlocks, motionComponentBytes == sizeof(int)));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private H264MotionSample ReadMotion(ReadOnlySpan<byte> motion, ReadOnlySpan<byte> modes, int index)
        {
            byte mode = index < 0 ? byte.MaxValue : modes[index];
            if (mode == byte.MaxValue)
            {
                return new H264MotionSample(false, -1, 0, 0);
            }
            int reference = motion[index];
            if ((mode & 127) != InterMode || reference == byte.MaxValue)
            {
                return new H264MotionSample(true, -1, 0, 0);
            }
            H264StoredMotion vectors = new(motion[lumaBlocks..], lumaBlocks, motionComponentBytes == sizeof(int));
            (int motionX, int motionY) = vectors.Read(index);
            return new H264MotionSample(true, reference, motionX, motionY);
        }

        public void SetMotion(H264ReferenceList list, int x, int y, int width, int height, int reference, int motionX, int motionY)
        {
            ValidateMotionPartition(x, y, width, height, reference);
            Span<byte> motion = MotionStorage(list);
            Span<byte> indices = motion[..lumaBlocks];
            byte indexValue = reference == -1 ? byte.MaxValue : (byte)reference;
            Span<byte> modes = lumaModes.Span;
            if (reference == -1)
            {
                motionX = 0;
                motionY = 0;
            }
            int stride = Width / 4;
            int start = BlockIndex(0, x, y);
            int columns = width / 4;
            if (motionComponentBytes == sizeof(int))
            {
                WriteWideMotion(motion[lumaBlocks..], indices, modes, start, stride, columns, height, indexValue, motionX, motionY);
                return;
            }
            if (motionX is < short.MinValue or > short.MaxValue || motionY is < short.MinValue or > short.MaxValue)
            {
                throw new InvalidDataException("The H.264 stored motion vector exceeds its supported range.");
            }
            WriteCompactMotion(motion[lumaBlocks..], indices, modes, start, stride, columns, height, indexValue,
                (short)motionX, (short)motionY);
        }

        private void WriteWideMotion(Span<byte> bytes, Span<byte> indices, Span<byte> modes, int start, int stride,
            int columns, int height, byte indexValue, int motionX, int motionY)
        {
            Span<int> vectors = MemoryMarshal.Cast<byte, int>(bytes);
            Span<int> vectorsX = vectors[..lumaBlocks];
            Span<int> vectorsY = vectors[lumaBlocks..];
            byte modeValue = InterMode | 128;
            for (int row = 0; row < height; row += 4, start += stride)
            {
                modes.Slice(start, columns).Fill(modeValue);
                indices.Slice(start, columns).Fill(indexValue);
                vectorsX.Slice(start, columns).Fill(motionX);
                vectorsY.Slice(start, columns).Fill(motionY);
            }
        }

        private void WriteCompactMotion(Span<byte> bytes, Span<byte> indices, Span<byte> modes, int start, int stride,
            int columns, int height, byte indexValue, short motionX, short motionY)
        {
            Span<uint> vectors = MemoryMarshal.Cast<byte, uint>(bytes);
            uint packed = (ushort)motionX | ((uint)(ushort)motionY << 16);
            byte modeValue = InterMode | 128;
            for (int row = 0; row < height; row += 4, start += stride)
            {
                modes.Slice(start, columns).Fill(modeValue);
                indices.Slice(start, columns).Fill(indexValue);
                vectors.Slice(start, columns).Fill(packed);
            }
        }

        public void SetReference(H264ReferenceList list, int x, int y, int width, int height, int reference)
        {
            ValidateMotionPartition(x, y, width, height, reference);
            Span<byte> indices = ReferenceIndices(list);
            byte value = reference == -1 ? byte.MaxValue : (byte)reference;
            int start = BlockIndex(0, x, y);
            for (int row = 0; row < height; row += 4, start += Width / 4)
            {
                indices.Slice(start, width / 4).Fill(value);
            }
        }

        private Span<int> WideMotionComponents(H264ReferenceList list)
        {
            if (motionComponentBytes != sizeof(int))
            {
                throw new InvalidOperationException("The H.264 picture stores compact motion vectors.");
            }
            return MemoryMarshal.Cast<byte, int>(MotionStorage(list)[lumaBlocks..]);
        }

        private Span<byte> MotionStorage(H264ReferenceList list) =>
            Metadata.Slice(MotionOffset(list), lumaBlocks * MotionBytesPerBlock);

        private int MotionOffset(H264ReferenceList list)
        {
            int offset = list switch
            {
                H264ReferenceList.L0 => 0,
                H264ReferenceList.L1 when referenceLists == 2 => lumaBlocks * MotionBytesPerBlock,
                H264ReferenceList.L1 => throw new InvalidOperationException("This H.264 picture has no L1 motion storage."),
                _ => throw new ArgumentOutOfRangeException(nameof(list))
            };
            return modesOffset + lumaBlocks + offset;
        }

        private void ValidateMotionPartition(int x, int y, int width, int height, int reference)
        {
            if (x < 0 || y < 0 || width <= 0 || height <= 0 || x > Width - width || y > Height - height
                || ((x | y | width | height) & 3) != 0 || reference is < -1 or > 31)
            {
                throw new ArgumentOutOfRangeException(nameof(reference), "Invalid H.264 motion partition or reference index.");
            }
        }
    }
}
