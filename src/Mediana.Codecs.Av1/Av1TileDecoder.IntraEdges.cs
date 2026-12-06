// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1
{
    internal ref partial struct Av1TileDecoder<T> where T : unmanaged, IBinaryInteger<T>
    {
        private const byte DecodedFlag = 1;
        private const byte SmoothFlag = 2;

        private bool SmoothNeighbors(int plane, int row, int column)
        {
            int subX = sequence.PlaneShiftX(plane);
            int subY = sequence.PlaneShiftY(plane);
            int planeRow = row >> subY;
            int planeColumn = column >> subX;
            return HasDecodedFlag(plane, planeColumn, planeRow - 1, SmoothFlag) ||
                HasDecodedFlag(plane, planeColumn - 1, planeRow, SmoothFlag);
        }

        private bool IsDecoded(int plane, int column, int row) => HasDecodedFlag(plane, column, row, DecodedFlag);

        private bool HasDecodedFlag(int plane, int column, int row, byte flag) => column >= (bounds.ColumnStart >> sequence.PlaneShiftX(plane)) && row >= (bounds.RowStart >> sequence.PlaneShiftY(plane)) &&
            column < (bounds.ColumnEnd >> sequence.PlaneShiftX(plane)) && row < (bounds.RowEnd >> sequence.PlaneShiftY(plane)) &&
            (decoded[sequence.DecodedPlaneOffset(plane) + row * sequence.PlaneColumns(plane) + column] & flag) != 0;
    }
}
