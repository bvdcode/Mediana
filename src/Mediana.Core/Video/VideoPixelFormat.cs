// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Core.Video
{
    public class VideoPixelFormat : IEquatable<VideoPixelFormat>
    {
        private static readonly VideoPixelFormat[] GrayscaleFormats = Enumerable.Range(8, 9)
            .Select(depth => new VideoPixelFormat(FormattableString.Invariant($"gray{depth}"), new VideoPlaneFormat(1, 1, (depth + 7) / 8)))
            .ToArray();

        public VideoPixelFormat(string name, params VideoPlaneFormat[] planes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(planes);
            if (planes.Length == 0 || planes.Any(plane => plane is null))
            {
                throw new ArgumentException("At least one non-null plane is required.", nameof(planes));
            }
            Name = name;
            Planes = Array.AsReadOnly((VideoPlaneFormat[])planes.Clone());
        }

        public string Name { get; }
        public IReadOnlyList<VideoPlaneFormat> Planes { get; }

        /// <summary>Compares sample interpretation and storage layout. Base formats use the ordinal name
        /// as their sample interpretation identifier; planar formats describe it with typed components.</summary>
        public bool Equals(VideoPixelFormat? other) => ReferenceEquals(this, other) ||
            other is not null && GetType() == other.GetType() && EqualsInterpretation(other) &&
            Planes.SequenceEqual(other.Planes);

        protected virtual bool EqualsInterpretation(VideoPixelFormat other) => Name == other.Name;
        protected virtual int InterpretationHashCode() => StringComparer.Ordinal.GetHashCode(Name);

        public override bool Equals(object? obj) => obj is VideoPixelFormat other && Equals(other);

        public override int GetHashCode()
        {
            HashCode hash = new();
            hash.Add(GetType());
            hash.Add(InterpretationHashCode());
            for (int i = 0; i < Planes.Count; i++)
            {
                hash.Add(Planes[i]);
            }
            return hash.ToHashCode();
        }

        public static bool operator ==(VideoPixelFormat? left, VideoPixelFormat? right) =>
            ReferenceEquals(left, right) || left is not null && left.Equals(right);
        public static bool operator !=(VideoPixelFormat? left, VideoPixelFormat? right) => !(left == right);

        /// <summary>Returns a single unsigned luma plane at a precision from eight through sixteen bits.
        /// Samples above eight bits occupy the low bits of native-endian words.</summary>
        public static VideoPixelFormat GetGray(int bitDepth)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(bitDepth, 8);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(bitDepth, 16);
            return GrayscaleFormats[bitDepth - 8];
        }

        /// <summary>Returns the precision of a recognized single-plane unsigned luma format.</summary>
        public int? GetGrayBitDepth()
        {
            if (Planes.Count != 1 || Planes[0].BytesPerElement > 2) { return null; }
            for (int index = 0; index < GrayscaleFormats.Length; index++)
            {
                if (this == GrayscaleFormats[index]) { return 8 + index; }
            }
            return null;
        }

        /// <summary>Red, green, blue and straight (unassociated) alpha bytes.</summary>
        public static VideoPixelFormat Rgba32 { get; } = new("rgba32", new VideoPlaneFormat(1, 1, 4));
        /// <summary>RGB bytes.</summary>
        public static VideoPixelFormat Rgb24 { get; } = new("rgb24", new VideoPlaneFormat(1, 1, 3));
        /// <summary>BGR bytes.</summary>
        public static VideoPixelFormat Bgr24 { get; } = new("bgr24", new VideoPlaneFormat(1, 1, 3));
        /// <summary>BGRA bytes. A is straight alpha.</summary>
        public static VideoPixelFormat Bgra32 { get; } = new("bgra32", new VideoPlaneFormat(1, 1, 4));
        /// <summary>ARGB bytes. A is straight alpha.</summary>
        public static VideoPixelFormat Argb32 { get; } = new("argb32", new VideoPlaneFormat(1, 1, 4));
        /// <summary>ABGR bytes. A is straight alpha.</summary>
        public static VideoPixelFormat Abgr32 { get; } = new("abgr32", new VideoPlaneFormat(1, 1, 4));
        /// <summary>RGBX bytes. X is ignored.</summary>
        public static VideoPixelFormat Rgbx32 { get; } = new("rgbx32", new VideoPlaneFormat(1, 1, 4));
        /// <summary>BGRX bytes. X is ignored.</summary>
        public static VideoPixelFormat Bgrx32 { get; } = new("bgrx32", new VideoPlaneFormat(1, 1, 4));
        /// <summary>XRGB bytes. X is ignored.</summary>
        public static VideoPixelFormat Xrgb32 { get; } = new("xrgb32", new VideoPlaneFormat(1, 1, 4));
        /// <summary>XBGR bytes. X is ignored.</summary>
        public static VideoPixelFormat Xbgr32 { get; } = new("xbgr32", new VideoPlaneFormat(1, 1, 4));
        /// <summary>Opaque black and white pixels packed MSB-first. Set bits are black; each row starts on a byte boundary.</summary>
        public static VideoPixelFormat Bilevel1 { get; } = new("bilevel1", new VideoPlaneFormat(8, 1, 1));
        /// <summary>One plane of unsigned eight-bit luma samples.</summary>
        public static VideoPixelFormat Gray8 { get; } = GetGray(8);
        /// <summary>One plane of ten-bit luma in the low bits of native-endian unsigned 16-bit words.</summary>
        public static VideoPixelFormat Gray10 { get; } = GetGray(10);
        /// <summary>One plane of twelve-bit luma in the low bits of native-endian unsigned 16-bit words.</summary>
        public static VideoPixelFormat Gray12 { get; } = GetGray(12);
        /// <summary>One plane of fourteen-bit luma in the low bits of native-endian unsigned 16-bit words.</summary>
        public static VideoPixelFormat Gray14 { get; } = GetGray(14);
        /// <summary>One plane of native-endian unsigned 16-bit luma samples.</summary>
        public static VideoPixelFormat Gray16 { get; } = GetGray(16);
        /// <summary>Cyan, magenta, yellow and black ink coverage bytes: zero is no ink, 255 is full ink. No alpha channel.</summary>
        public static VideoPixelFormat Cmyk32 { get; } = new("cmyk32", new VideoPlaneFormat(1, 1, 4));
        /// <summary>Native-endian IEEE float32 red, green, blue and premultiplied alpha. RGB retains negative and HDR values.</summary>
        public static VideoPixelFormat RgbaFloat32Premultiplied { get; } = new("rgba-float32-premultiplied", new VideoPlaneFormat(1, 1, 16));
        /// <summary>Eight-bit Y followed by interleaved Cb, Cr pairs at half resolution in each direction.</summary>
        public static VideoPixelFormat Nv12 { get; } = new("nv12", new VideoPlaneFormat(1, 1, 1), new VideoPlaneFormat(2, 2, 2));
        /// <summary>Eight-bit Y followed by interleaved Cr, Cb pairs at half resolution in each direction.</summary>
        public static VideoPixelFormat Nv21 { get; } = new("nv21", new VideoPlaneFormat(1, 1, 1), new VideoPlaneFormat(2, 2, 2));
        /// <summary>Y and interleaved Cb, Cr in 4:2:0. Samples occupy the high ten bits of little-endian words.</summary>
        public static VideoPixelFormat P010 { get; } = new("p010", new VideoPlaneFormat(1, 1, 2), new VideoPlaneFormat(2, 2, 4));
        /// <summary>Y and interleaved Cb, Cr in 4:2:0, stored as little-endian 16-bit words.</summary>
        public static VideoPixelFormat P016 { get; } = new("p016", new VideoPlaneFormat(1, 1, 2), new VideoPlaneFormat(2, 2, 4));
        public static VideoPixelFormat Yuv420P8 { get; } =
            new PlanarVideoPixelFormat("yuv420p8", PlanarColorModel.Yuv, 8, 2, 2);
        /// <summary>8-bit planar YUV 4:2:0 with a full-resolution straight alpha plane.</summary>
        public static VideoPixelFormat Yuva420P8 { get; } =
            new PlanarVideoPixelFormat("yuva420p8", PlanarColorModel.Yuv, 8, 2, 2, 8);
        public static VideoPixelFormat Yuv420P9 { get; } = new PlanarVideoPixelFormat("yuv420p9", PlanarColorModel.Yuv, 9, 2, 2);
        /// <summary>Planar Y/Cb/Cr with 4:2:0 subsampling. Samples occupy the low ten bits of native-endian unsigned 16-bit words.</summary>
        public static VideoPixelFormat Yuv420P10 { get; } =
            new PlanarVideoPixelFormat("yuv420p10", PlanarColorModel.Yuv, 10, 2, 2);
        public static VideoPixelFormat Yuv422P8 { get; } = new PlanarVideoPixelFormat("yuv422p8", PlanarColorModel.Yuv, 8, 2, 1);
        public static VideoPixelFormat Yuv411P8 { get; } = new PlanarVideoPixelFormat("yuv411p8", PlanarColorModel.Yuv, 8, 4, 1);
        public static VideoPixelFormat Yuv422P9 { get; } = new PlanarVideoPixelFormat("yuv422p9", PlanarColorModel.Yuv, 9, 2, 1);
        public static VideoPixelFormat Yuv422P10 { get; } = new PlanarVideoPixelFormat("yuv422p10", PlanarColorModel.Yuv, 10, 2, 1);
        public static VideoPixelFormat Yuv422P12 { get; } = new PlanarVideoPixelFormat("yuv422p12", PlanarColorModel.Yuv, 12, 2, 1);
        public static VideoPixelFormat Yuv422P14 { get; } = new PlanarVideoPixelFormat("yuv422p14", PlanarColorModel.Yuv, 14, 2, 1);
        public static VideoPixelFormat Yuv422P16 { get; } = new PlanarVideoPixelFormat("yuv422p16", PlanarColorModel.Yuv, 16, 2, 1);
        public static VideoPixelFormat Yuv444P8 { get; } = new PlanarVideoPixelFormat("yuv444p8", PlanarColorModel.Yuv, 8);
        public static VideoPixelFormat Yuv444P9 { get; } = new PlanarVideoPixelFormat("yuv444p9", PlanarColorModel.Yuv, 9);
        public static VideoPixelFormat Yuv444P10 { get; } = new PlanarVideoPixelFormat("yuv444p10", PlanarColorModel.Yuv, 10);
        public static VideoPixelFormat Yuv444P12 { get; } = new PlanarVideoPixelFormat("yuv444p12", PlanarColorModel.Yuv, 12);
        public static VideoPixelFormat Yuv444P14 { get; } = new PlanarVideoPixelFormat("yuv444p14", PlanarColorModel.Yuv, 14);
        public static VideoPixelFormat Yuv444P16 { get; } = new PlanarVideoPixelFormat("yuv444p16", PlanarColorModel.Yuv, 16);
        public static VideoPixelFormat GbrP8 { get; } = new PlanarVideoPixelFormat("gbrp8", PlanarColorModel.Gbr, 8);
        /// <summary>Eight-bit planar G/B/R with a full-resolution straight alpha plane.</summary>
        public static VideoPixelFormat GbraP8 { get; } = new PlanarVideoPixelFormat("gbrap8", PlanarColorModel.Gbr, 8, 1, 1, 8);
        public static VideoPixelFormat GbrP9 { get; } = new PlanarVideoPixelFormat("gbrp9", PlanarColorModel.Gbr, 9);
        public static VideoPixelFormat GbrP10 { get; } = new PlanarVideoPixelFormat("gbrp10", PlanarColorModel.Gbr, 10);
        public static VideoPixelFormat GbrP12 { get; } = new PlanarVideoPixelFormat("gbrp12", PlanarColorModel.Gbr, 12);
        public static VideoPixelFormat GbrP14 { get; } = new PlanarVideoPixelFormat("gbrp14", PlanarColorModel.Gbr, 14);
        public static VideoPixelFormat GbrP16 { get; } = new PlanarVideoPixelFormat("gbrp16", PlanarColorModel.Gbr, 16);
        public static VideoPixelFormat Yuv420P12 { get; } = new PlanarVideoPixelFormat("yuv420p12", PlanarColorModel.Yuv, 12, 2, 2);
        public static VideoPixelFormat Yuv420P14 { get; } = new PlanarVideoPixelFormat("yuv420p14", PlanarColorModel.Yuv, 14, 2, 2);
        public static VideoPixelFormat Yuv420P16 { get; } = new PlanarVideoPixelFormat("yuv420p16", PlanarColorModel.Yuv, 16, 2, 2);
    }
}
