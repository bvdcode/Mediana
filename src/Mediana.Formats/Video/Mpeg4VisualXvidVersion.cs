// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Text;

namespace Mediana.Formats.Video
{
    /// <summary>Reads the Xvid bitstream version from MPEG-4 Visual user data.</summary>
    public static class Mpeg4VisualXvidVersion
    {
        public static bool TryRead(ReadOnlySpan<byte> userData, out int version)
        {
            ReadOnlySpan<byte> prefix = "XviD"u8;
            if (userData.Length <= prefix.Length || !userData.StartsWith(prefix) ||
                userData[prefix.Length] is < (byte)'0' or > (byte)'9')
            {
                version = default;
                return false;
            }
            return Utf8Parser.TryParse(userData[prefix.Length..], out version, out _);
        }
    }
}
