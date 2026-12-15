// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly struct H264MacroblockGrid
    {
        private const byte Unknown = byte.MaxValue;
        private readonly H264PictureLayout layout;
        private readonly int columns;
        private readonly int rows;
        private readonly Memory<byte> fieldPairs;

        public H264MacroblockGrid(H264PictureLayout layout, int columns, Memory<byte> fieldPairs)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
            int count = layout.MacroblockAdaptiveFrameField ? layout.MacroblockCount / 2 : 0;
            if (fieldPairs.Length != count)
            {
                throw new ArgumentException("The H.264 field-pair map must match the picture geometry.", nameof(fieldPairs));
            }
            this.layout = layout;
            this.columns = columns;
            rows = layout.MacroblockCount / columns;
            this.fieldPairs = fieldPairs;
            fieldPairs.Span.Fill(Unknown);
        }

        public void SetFieldPair(int address, bool field)
        {
            ValidateAddress(address);
            if (!layout.MacroblockAdaptiveFrameField || (address & 1) != 0)
            {
                throw new ArgumentException("A field-pair mode requires an MBAFF pair address.", nameof(address));
            }
            byte value = field ? (byte)1 : (byte)0;
            ref byte existing = ref fieldPairs.Span[address / 2];
            if (existing != Unknown && existing != value)
            {
                throw new InvalidDataException("An H.264 macroblock pair changes its field mode.");
            }
            existing = value;
        }

        public bool IsField(int address)
        {
            ValidateAddress(address);
            if (!layout.MacroblockAdaptiveFrameField)
            {
                return layout.IsField;
            }
            return fieldPairs.Span[address / 2] switch
            {
                0 => false,
                1 => true,
                _ => throw new InvalidDataException("The H.264 macroblock pair has no decoded field mode.")
            };
        }

        public bool InferFieldPair(int address, int firstMacroblock, ReadOnlySpan<int> owners = default)
        {
            (int left, int top) = PairNeighbours(address, firstMacroblock, owners);
            return left >= 0 ? IsField(left) : top >= 0 && IsField(top);
        }

        internal (int Left, int Top) PairNeighbours(int address, int firstMacroblock, ReadOnlySpan<int> owners = default)
        {
            ValidateAddress(address);
            if (!layout.MacroblockAdaptiveFrameField || (address & 1) != 0)
            {
                throw new ArgumentException("Field-pair inference requires an MBAFF pair address.", nameof(address));
            }
            int left = address - 2;
            int top = address - columns * 2;
            bool hasLeft = left >= firstMacroblock && address / 2 % columns != 0 && SameSlice(owners, address, left);
            bool hasTop = top >= firstMacroblock && SameSlice(owners, address, top);
            return (hasLeft ? left : -1, hasTop ? top : -1);
        }

        public (int X, int Y) Position(int address)
        {
            ValidateAddress(address);
            if (!layout.MacroblockAdaptiveFrameField)
            {
                return (address % columns * 16, address / columns * 16);
            }
            (int row, int column) = Math.DivRem(address / 2, columns);
            return (column * 16, (row * 2 + (address & 1)) * 16);
        }

        public int Address(int x, int y)
        {
            if ((uint)x >= (uint)(columns * 16) || (uint)y >= (uint)(rows * 16))
            {
                throw new ArgumentOutOfRangeException(nameof(x));
            }
            if (!layout.MacroblockAdaptiveFrameField)
            {
                return y / 16 * columns + x / 16;
            }
            return (y / 32 * columns + x / 16) * 2 + y / 16 % 2;
        }

        internal (int Row, int Step) PixelRow(int address, int y, int height)
        {
            if (!layout.MacroblockAdaptiveFrameField || !IsField(address))
            {
                return (y, 1);
            }
            int pairStart = y & ~(2 * height - 1);
            int local = y & (height - 1);
            return (pairStart + 2 * local + (address & 1), 2);
        }

        public (int X, int Y, int RowStep) PixelOrigin(int address, int width, int height)
        {
            ValidateAddress(address);
            if (!layout.MacroblockAdaptiveFrameField)
            {
                return (address % columns * width, address / columns * height, 1);
            }
            return PairPixelOrigin(address, width, height, IsField(address));
        }

        private (int X, int Y, int RowStep) PairPixelOrigin(int address, int width, int height, bool field)
        {
            int parity = address & 1;
            (int row, int column) = Math.DivRem(address / 2, columns);
            int top = row * 2 * height;
            return (column * width, top + (field ? parity : parity * height), field ? 2 : 1);
        }

        public H264NeighbourLocation? Neighbour(int current, int x, int y, int width, int height, int firstMacroblock,
            bool? currentPairField = null, ReadOnlySpan<int> owners = default) =>
            Neighbour(current, x, y, width, height, firstMacroblock, currentPairField, owners, out _);

        internal H264NeighbourLocation? Neighbour(int current, int x, int y, int width, int height, int firstMacroblock,
            bool? currentPairField, ReadOnlySpan<int> owners, out bool neighbourField)
        {
            neighbourField = layout.IsField;
            ValidateAddress(current);
            if (x < -1 || x >= width * 2 || y < -1 || y >= height || (x >= width && y >= 0))
            {
                return null;
            }
            if (currentPairField.HasValue && !layout.MacroblockAdaptiveFrameField)
            {
                throw new ArgumentException("A pair mode can only be supplied for MBAFF neighbours.", nameof(currentPairField));
            }
            bool paired = layout.MacroblockAdaptiveFrameField;
            int unit = paired ? 2 : 1;
            int origin = paired ? current & ~1 : current;
            int candidate = origin;
            bool field = currentPairField ?? IsField(current);
            if (x < 0)
            {
                if (origin % (columns * unit) == 0)
                {
                    return null;
                }
                candidate -= unit;
                x += width;
            }
            else if (x >= width)
            {
                if ((origin + unit) % (columns * unit) == 0)
                {
                    return null;
                }
                candidate += unit;
                x -= width;
            }

            // Stay in pair-local coordinates. Only an upper neighbour can cross a pair row.
            if (paired)
            {
                int parity = current & 1;
                y = field ? 2 * y + parity : y + parity * height;
            }
            if (y < 0)
            {
                y += unit * height;
                candidate -= unit * columns;
            }
            if ((uint)candidate > (uint)current || candidate < firstMacroblock || !SameSlice(owners, current, candidate))
            {
                return null;
            }
            if (!paired)
            {
                return new(candidate, x, y);
            }
            neighbourField = candidate == origin ? field : IsField(candidate);
            H264NeighbourLocation location = PairSample(candidate, x, y, height, neighbourField);
            return location.Address > current || !SameSlice(owners, current, location.Address) ? null : location;
        }

        internal int NeighbourRowOffset(int current, int neighbour, int columnOffset)
        {
            if (!layout.MacroblockAdaptiveFrameField)
            {
                return neighbour == current + columnOffset ? 0 : -1;
            }

            // Only the current or preceding pair row can contribute a prediction sample.
            int pair = (current & ~1) + 2 * columnOffset;
            int parityOffset = (neighbour & 1) - (current & 1);
            return (neighbour & ~1) == pair ? parityOffset : parityOffset - 2;
        }

        private static bool SameSlice(ReadOnlySpan<int> owners, int a, int b) => owners.IsEmpty || owners[a] == owners[b];

        public H264NeighbourLocation? SampleLocation(int x, int y, int width, int height)
        {
            if (x < 0 || x >= columns * width || y < 0 || y >= rows * height)
            {
                return null;
            }
            if (!layout.MacroblockAdaptiveFrameField)
            {
                return new(y / height * columns + x / width, x % width, y % height);
            }
            int pair = (y / (2 * height) * columns + x / width) * 2;
            return PairSample(pair, x % width, y % (2 * height), height, IsField(pair));
        }

        private static H264NeighbourLocation PairSample(int pair, int x, int y, int height, bool field) =>
            field ? new(pair + (y & 1), x, y / 2)
                : y >= height ? new(pair + 1, x, y - height) : new(pair, x, y);

        private void ValidateAddress(int address)
        {
            if ((uint)address >= (uint)layout.MacroblockCount)
            {
                throw new ArgumentOutOfRangeException(nameof(address));
            }
        }
    }
}
