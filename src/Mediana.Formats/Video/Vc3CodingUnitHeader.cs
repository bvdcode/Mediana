// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Formats.Video
{
    /// <summary>The in-band header of one VC-3 frame or field.</summary>
    public readonly struct Vc3CodingUnitHeader
    {
        public const string CodecId = "vc3";
        public const int RowIndexOffset = 0x170;
        public const int MinimumHeaderSize = 640;
        private const int MaximumDimension = 16384;
        private const int MaximumHeaderSize = RowIndexOffset + MaximumDimension / 16 * sizeof(uint);
        private const uint EndSignature = 0x600dc0de;

        private Vc3CodingUnitHeader(ReadOnlySpan<byte> data, Vc3CompressionProfile profile)
        {
            Profile = profile;
            Version = data[4];
            HeaderBytes = (int)BinaryPrimitives.ReadUInt32BigEndian(data);
            int width = BinaryPrimitives.ReadUInt16BigEndian(data[0x1a..]);
            int height = BinaryPrimitives.ReadUInt16BigEndian(data[0x18..]);
            Width = profile.IsHighResolution ? width : profile.StoredWidth;
            UnitHeight = height;
            RowCount = BinaryPrimitives.ReadUInt16BigEndian(data[0x16c..]);
            ColumnCount = (Width + 15) / 16;
            FieldCountCode = data[5] & 3;
            VariableRate = (data[5] & 0x10) != 0;
            AdaptiveMacroblocks = (data[6] & 0x20) != 0;
            HasChecksum = (data[6] & 0x10) != 0;
            HasAlpha = (data[7] & 1) != 0;
            LosslessAlpha = (data[7] & 2) != 0;
            PremultipliedAlpha = (data[7] & 4) != 0;
            IsInterlaced = (data[0x22] & 4) != 0 || profile.SeparateFields;
            Precision = (data[0x21] >> 5) switch
            {
                1 => 8,
                2 => 10,
                3 => 12,
                _ => throw new InvalidDataException("The VC-3 coefficient range is reserved."),
            };
            Sampling = ((data[0x2c] >> 5) & 3) switch
            {
                0 => VideoChromaSampling.Sampling422,
                1 when profile.IsHighResolution => VideoChromaSampling.Sampling420,
                2 => VideoChromaSampling.Sampling444,
                _ => throw new InvalidDataException("The VC-3 sampling mode is reserved."),
            };
            IsRgb = (data[0x2c] & 1) != 0;
            AspectRatio = ReadAspectRatio(data, profile, Version);
            Color = ReadColor((data[0x2c] >> 1) & 3, IsRgb, Sampling);

            ValidateGeometry(width, height);
            uint declaredBytes = BinaryPrimitives.ReadUInt32BigEndian(data[8..]);
            if (Version >= 5 && (declaredBytes > int.MaxValue || declaredBytes <= HeaderBytes + sizeof(uint) ||
                (declaredBytes & 3) != 0))
            {
                throw new InvalidDataException("The VC-3 coding unit size is invalid.");
            }
            FixedUnitBytes = (Version, VariableRate) switch
            {
                ( >= 5, _) => (int)declaredBytes,
                (_, true) => null,
                _ => profile.GetFixedUnitSize(ColumnCount, RowCount, HasAlpha && !LosslessAlpha),
            };
        }

        public Vc3CompressionProfile Profile { get; }
        public int Version { get; }
        public int Width { get; }
        public int UnitHeight { get; }
        public int FrameHeight => Profile.SeparateFields ? 2 * UnitHeight : UnitHeight;
        public int HeaderBytes { get; }
        public int RowCount { get; }
        public int ColumnCount { get; }
        public int FieldCountCode { get; }
        public int Precision { get; }
        public VideoChromaSampling Sampling { get; }
        public bool IsRgb { get; }
        public bool IsInterlaced { get; }
        public bool AdaptiveMacroblocks { get; }
        public bool HasChecksum { get; }
        public bool HasAlpha { get; }
        public bool LosslessAlpha { get; }
        public bool PremultipliedAlpha { get; }
        public bool VariableRate { get; }
        public int? FixedUnitBytes { get; }
        public SampleAspectRatio? AspectRatio { get; }
        public VideoColorInfo Color { get; }

        public static bool HasHeaderPrefix(ReadOnlySpan<byte> data)
        {
            if (data.Length < 5)
            {
                return false;
            }
            uint size = BinaryPrimitives.ReadUInt32BigEndian(data);
            return data[4] switch
            {
                1 or 2 => size == MinimumHeaderSize,
                3 or 4 or 5 => size is >= MinimumHeaderSize and <= MaximumHeaderSize && (size & 3) == 0,
                _ => false,
            };
        }

        /// <summary>Reads the fixed part of the header without reading the sample or its row index.</summary>
        public static Vc3CodingUnitHeader Read(ReadOnlySpan<byte> data)
        {
            if (data.Length < RowIndexOffset || !HasHeaderPrefix(data))
            {
                throw new InvalidDataException("The VC-3 coding unit header is invalid or truncated.");
            }
            Vc3CompressionProfile profile = Vc3CompressionProfile.Get(BinaryPrimitives.ReadInt32BigEndian(data[0x28..]));
            return new(data, profile);
        }

        /// <summary>Checks that this coding unit and its footer fit within a complete packet.</summary>
        public ReadOnlySpan<byte> ReadUnit(ReadOnlySpan<byte> packet, CancellationToken token = default)
        {
            int unitBytes = FixedUnitBytes ?? packet.Length;
            if (unitBytes > packet.Length || unitBytes <= HeaderBytes + sizeof(uint) || (unitBytes & 3) != 0)
            {
                throw new InvalidDataException("The VC-3 coding unit is truncated or misaligned.");
            }
            ReadOnlySpan<byte> unit = packet[..unitBytes];
            if (HasChecksum)
            {
                token.ThrowIfCancellationRequested();
                if (NonReflectedIeeeCrc32.Compute(unit) != 0)
                {
                    throw new InvalidDataException("The VC-3 coding unit checksum does not match.");
                }
            }
            else if (BinaryPrimitives.ReadUInt32BigEndian(unit[^sizeof(uint)..]) != EndSignature)
            {
                throw new InvalidDataException("The VC-3 coding unit end signature is invalid.");
            }
            return unit;
        }

        private void ValidateGeometry(int signaledWidth, int height)
        {
            if (Version < Profile.MinimumVersion || signaledWidth is < 1 or > MaximumDimension ||
                height is < 1 or > MaximumDimension || (!Profile.IsHighResolution && height != Profile.StoredHeight) ||
                RowCount != (height + 15) / 16 || RowIndexOffset + RowCount * sizeof(uint) > HeaderBytes)
            {
                throw new InvalidDataException("The VC-3 video geometry disagrees with its coding unit header.");
            }
            if ((!Profile.IsHighResolution && signaledWidth != Width && signaledWidth * 3 != Width * 4) ||
                (Profile.SeparateFields ? FieldCountCode is not (2 or 3) : FieldCountCode != 1) ||
                (Profile.IsHighResolution && IsInterlaced) || AdaptiveMacroblocks != (Profile.Id == 1260) ||
                (VariableRate && !Profile.IsHighResolution))
            {
                throw new InvalidDataException("The VC-3 frame or field layout disagrees with its compression ID.");
            }
            bool fullChroma = Profile.Id is 1256 or 1270 or 1300 or 1301;
            if (fullChroma != (Sampling == VideoChromaSampling.Sampling444) || (IsRgb && !fullChroma) ||
                (LosslessAlpha && (!HasAlpha || Profile.Id != 1270 || !VariableRate)))
            {
                throw new InvalidDataException("The VC-3 component layout disagrees with its compression ID.");
            }
        }

        private static SampleAspectRatio? ReadAspectRatio(ReadOnlySpan<byte> data, Vc3CompressionProfile profile, int version)
        {
            int numerator = ((data[0x1c] & 12) << 6) | data[0x1f];
            int denominator = ((data[0x1c] & 3) << 8) | data[0x20];
            if (version >= 3 && numerator != 0 && denominator != 0)
            {
                return new(numerator, denominator);
            }
            return profile.StoredWidth switch
            {
                1440 or 960 => new(4, 3),
                1920 or 1280 => new(1, 1),
                _ => null,
            };
        }

        private static VideoColorInfo ReadColor(int volume, bool rgb, VideoChromaSampling sampling)
        {
            (ColorPrimaries primaries, TransferFunction transfer, MatrixCoefficients matrix) = volume switch
            {
                0 => (ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709),
                1 => (ColorPrimaries.Bt2020, TransferFunction.Bt709, MatrixCoefficients.Bt2020NonConstant),
                2 => (ColorPrimaries.Bt2020, TransferFunction.Bt709, MatrixCoefficients.Bt2020Constant),
                _ => (ColorPrimaries.Unspecified, TransferFunction.Unspecified, MatrixCoefficients.Unspecified),
            };
            ChromaLocation location = sampling == VideoChromaSampling.Sampling422 ? ChromaLocation.Left : ChromaLocation.Unspecified;
            return new(primaries, transfer, rgb ? MatrixCoefficients.Rgb : matrix, ColorRange.Unspecified, location);
        }
    }
}
