// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Text;

namespace Mediana.Formats.Video
{
    /// <summary>DivX encoder identification carried in MPEG-4 Visual user data.</summary>
    public readonly record struct Mpeg4VisualDivxVersion(int Version, int Build)
    {
        public static bool TryRead(ReadOnlySpan<byte> data, out Mpeg4VisualDivxVersion result)
        {
            result = default;
            if (!data.StartsWith("DivX"u8) || !TryReadNumber(data[4..], out int version, out int length))
            {
                return false;
            }
            ReadOnlySpan<byte> buildData = data[(4 + length)..];
            if (buildData.StartsWith("Build"u8)) { buildData = buildData[5..]; }
            else if (buildData.StartsWith("b"u8)) { buildData = buildData[1..]; }
            else { return false; }
            if (!TryReadNumber(buildData, out int build, out _)) { return false; }
            result = new(version, build);
            return true;
        }

        private static bool TryReadNumber(ReadOnlySpan<byte> data, out int value, out int length)
        {
            value = 0;
            length = 0;
            return !data.IsEmpty && data[0] is >= (byte)'0' and <= (byte)'9' &&
                Utf8Parser.TryParse(data, out value, out length);
        }
    }
}
