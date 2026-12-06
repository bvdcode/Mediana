// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    /// <summary>Control-point displacements for a rectangular global-motion VOP.</summary>
    public readonly record struct Mpeg4SpriteTrajectory((int X, int Y) Origin, (int X, int Y) Horizontal, (int X, int Y) Vertical)
    {
        public static Mpeg4SpriteTrajectory Read(ref Mpeg4VisualBitReader bits, Mpeg4VisualConfiguration configuration,
            bool legacyDivxMarker = false)
        {
            if (configuration.SpriteMode != 2 || configuration.SpriteBrightnessChange || configuration.SpritePoints > 3)
            {
                throw new NotSupportedException("The MPEG-4 Visual sprite requires an unsupported warping mode.");
            }
            (int X, int Y) origin = configuration.SpritePoints >= 1 ? ReadPoint(ref bits, legacyDivxMarker) : default;
            (int X, int Y) horizontal = configuration.SpritePoints >= 2 ? ReadPoint(ref bits, legacyDivxMarker) : default;
            (int X, int Y) vertical = configuration.SpritePoints >= 3 ? ReadPoint(ref bits, legacyDivxMarker) : default;
            return new(origin, horizontal, vertical);
        }

        private static (int X, int Y) ReadPoint(ref Mpeg4VisualBitReader bits, bool legacyDivxMarker)
        {
            int x = ReadDisplacement(ref bits);
            if (!legacyDivxMarker) { bits.Marker(); }
            int y = ReadDisplacement(ref bits);
            bits.Marker();
            return (x, y);
        }

        private static int ReadDisplacement(ref Mpeg4VisualBitReader bits)
        {
            int prefix = bits.Read(2);
            if (prefix == 0) { return 0; }
            int length = ((prefix << 1) | bits.Read(1)) - 1;
            if (length == 6)
            {
                while (bits.Flag())
                {
                    if (++length > 14) { throw new InvalidDataException("Invalid MPEG-4 Visual sprite displacement code."); }
                }
            }
            int value = bits.Read(length);
            return value < (1 << (length - 1)) ? value - (1 << length) + 1 : value;
        }
    }
}
