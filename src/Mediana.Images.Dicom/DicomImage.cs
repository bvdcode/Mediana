// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Mediana.Core.Video;

namespace Mediana.Images.Dicom
{
    internal class DicomImage
    {
        public const int SignatureOffset = 128;
        public const int HeaderLength = SignatureOffset + 4;
        private const ushort MetaInformationGroup = 2;
        private const uint TransferSyntaxUid = 0x00020010;
        private const string ImplicitLittleEndian = "1.2.840.10008.1.2";
        private const string ExplicitLittleEndian = "1.2.840.10008.1.2.1";

        public string TransferSyntax { get; private init; } = string.Empty;
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int FrameCount { get; private set; } = 1;
        public int SamplesPerPixel { get; private set; }
        public string PhotometricInterpretation { get; private set; } = string.Empty;
        public int BitsAllocated { get; private set; }
        public int BitsStored { get; private set; }
        public int? HighBit { get; private set; }
        public int? Representation { get; private set; }
        public double? WindowCenter { get; private set; }
        public double? WindowWidth { get; private set; }
        public string? WindowFunction { get; private set; }
        public double? RescaleIntercept { get; private set; }
        public double? RescaleSlope { get; private set; }
        public string? PresentationShape { get; private set; }
        public bool HasModalityLut { get; private set; }
        public bool HasVoiLut { get; private set; }
        public bool HasPresentationLut { get; private set; }
        public bool HasFunctionalGroups { get; private set; }
        private SampleAspectRatio? PixelAspectRatio { get; set; }
        private SampleAspectRatio? PhysicalAspectRatio { get; set; }
        private int? PaddingValue { get; set; }
        private int? PaddingLimit { get; set; }
        public SampleAspectRatio AspectRatio => PhysicalAspectRatio ?? PixelAspectRatio ?? SampleAspectRatio.Square;
        public ReadOnlyMemory<byte> PixelData { get; private set; }

        public int Mask => (1 << BitsStored) - 1;
        public bool Signed => Representation == 1;
        public int MinimumSample => Signed ? -(1 << (BitsStored - 1)) : 0;

        public static bool HasSignature(ReadOnlySpan<byte> prefix) =>
            prefix.Length >= HeaderLength && prefix.Slice(SignatureOffset, 4).SequenceEqual("DICM"u8);

        public static DicomImage Read(ReadOnlyMemory<byte> encoded, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!HasSignature(encoded.Span)) { throw new InvalidDataException("Missing DICOM Part 10 signature."); }

            DicomDataSetReader reader = new(encoded.Span, HeaderLength, token);
            string syntax = ReadTransferSyntax(ref reader);
            bool explicitVr = syntax switch
            {
                ImplicitLittleEndian => false,
                ExplicitLittleEndian => true,
                _ => throw new NotSupportedException("DICOM preview supports native implicit and explicit VR little-endian transfer syntaxes.")
            };

            DicomImage result = new() { TransferSyntax = syntax };
            uint previousTag = 0;
            while (!reader.End)
            {
                DicomElement element = reader.Read(explicitVr);
                if (element.Tag <= previousTag) { throw new InvalidDataException("DICOM data set tags must be ordered and unique."); }
                previousTag = element.Tag;
                if (element.Tag is 0x7fe00008 or 0x7fe00009)
                {
                    throw new NotSupportedException("DICOM floating-point pixel data is not supported.");
                }
                if (element.Tag == DicomDataSetReader.PixelData)
                {
                    result.PixelData = encoded.Slice(element.Offset, element.Value.Length);
                    result.ValidatePixelModule();
                    return result;
                }
                result.ReadAttribute(element);
            }

            throw new NotSupportedException("The DICOM data set does not contain pixel data.");
        }

        public ReadOnlySpan<byte> FirstMonochromeFrame()
        {
            if (SamplesPerPixel != 1 || PhotometricInterpretation is not ("MONOCHROME1" or "MONOCHROME2") ||
                BitsAllocated is not (8 or 16))
            {
                throw new NotSupportedException("DICOM preview supports monochrome frames with 8-bit or 16-bit pixel storage.");
            }

            long frameBytes = (long)Width * Height * (BitsAllocated / 8);
            if (frameBytes > PixelData.Length / FrameCount)
            {
                throw new InvalidDataException("Truncated DICOM native pixel data.");
            }
            long pixelBytes = frameBytes * FrameCount;
            if (pixelBytes + (pixelBytes & 1) != PixelData.Length)
            {
                throw new InvalidDataException("DICOM pixel data length does not match the image dimensions and frame count.");
            }
            return PixelData.Span[..(int)frameBytes];
        }

        public (int Minimum, int Maximum) Padding()
        {
            if (PaddingValue is not int rawValue)
            {
                if (PaddingLimit is not null) { throw new InvalidDataException("DICOM pixel padding range requires a padding value."); }
                return (int.MaxValue, int.MinValue);
            }
            int rawLimit = PaddingLimit ?? rawValue;
            int value = Signed ? unchecked((short)rawValue) : rawValue;
            int limit = Signed ? unchecked((short)rawLimit) : rawLimit;
            int minimum = MinimumSample, maximum = MinimumSample + Mask;
            if (value < minimum || value > maximum || limit < minimum || limit > maximum ||
                (PhotometricInterpretation == "MONOCHROME1" ? value < limit : value > limit))
            {
                throw new InvalidDataException("Invalid DICOM pixel padding range.");
            }
            return (Math.Min(value, limit), Math.Max(value, limit));
        }

        private void ValidatePixelModule()
        {
            if (Width == 0 || Height == 0 || SamplesPerPixel == 0 || BitsAllocated == 0 || BitsStored == 0 ||
                BitsStored > BitsAllocated || HighBit != BitsStored - 1 || Representation is not (0 or 1) ||
                PhotometricInterpretation.Length == 0 || PixelData.IsEmpty)
            {
                throw new InvalidDataException("Invalid or incomplete DICOM Image Pixel Module.");
            }
        }

        private static string ReadTransferSyntax(ref DicomDataSetReader reader)
        {
            string? transferSyntax = null;
            while (!reader.End && reader.NextGroup == MetaInformationGroup)
            {
                DicomElement element = reader.Read(true);
                if (element.Tag != TransferSyntaxUid) { continue; }
                if (transferSyntax is not null) { throw new InvalidDataException("Duplicate DICOM transfer syntax UID."); }
                transferSyntax = Text(element.Value, 64);
            }
            return !string.IsNullOrEmpty(transferSyntax) ? transferSyntax :
                throw new InvalidDataException("Missing DICOM transfer syntax UID.");
        }

        private void ReadAttribute(DicomElement element)
        {
            ReadOnlySpan<byte> value = element.Value;
            switch (element.Tag)
            {
                case 0x00280002: SamplesPerPixel = UnsignedShort(value); break;
                case 0x00280004: PhotometricInterpretation = Text(value, 16); break;
                case 0x00280008: FrameCount = PositiveInteger(value); break;
                case 0x00280010: Height = UnsignedShort(value); break;
                case 0x00280011: Width = UnsignedShort(value); break;
                case 0x00280030: PhysicalAspectRatio = DicomSpacing.Read(value, Height, Width); break;
                case 0x00280034:
                    int delimiter = value.IndexOf((byte)'\\');
                    if (delimiter < 0) { throw new InvalidDataException("Invalid DICOM pixel aspect ratio."); }
                    PixelAspectRatio = new(PositiveInteger(value[(delimiter + 1)..]), PositiveInteger(value[..delimiter]));
                    break;
                case 0x00280100: BitsAllocated = UnsignedShort(value); break;
                case 0x00280101: BitsStored = UnsignedShort(value); break;
                case 0x00280102: HighBit = UnsignedShort(value); break;
                case 0x00280103: Representation = UnsignedShort(value); break;
                case 0x00280120: PaddingValue = UnsignedShort(value); break;
                case 0x00280121: PaddingLimit = UnsignedShort(value); break;
                case 0x00281050: WindowCenter = OptionalDecimal(First(value)); break;
                case 0x00281051: WindowWidth = OptionalDecimal(First(value)); break;
                case 0x00281052: RescaleIntercept = OptionalDecimal(value); break;
                case 0x00281053: RescaleSlope = OptionalDecimal(value); break;
                case 0x00281056: WindowFunction = Text(value, 16); break;
                case 0x00283000: HasModalityLut = true; break;
                case 0x00283010: HasVoiLut = true; break;
                case 0x20500010: HasPresentationLut = true; break;
                case 0x20500020: PresentationShape = Text(value, 16); break;
                case 0x52009229:
                case 0x52009230: HasFunctionalGroups = true; break;
            }
        }

        private static int UnsignedShort(ReadOnlySpan<byte> value) => value.Length == 2
            ? BinaryPrimitives.ReadUInt16LittleEndian(value)
            : throw new InvalidDataException("Invalid DICOM unsigned short value length.");

        private static int PositiveInteger(ReadOnlySpan<byte> value) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number > 0
                ? number : throw new InvalidDataException("Invalid DICOM positive integer attribute.");

        private static double? OptionalDecimal(ReadOnlySpan<byte> value) => value.Trim((byte)' ').IsEmpty
            ? null
            : double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
                ? number : throw new InvalidDataException("Invalid DICOM decimal string attribute.");

        private static ReadOnlySpan<byte> First(ReadOnlySpan<byte> value)
        {
            int delimiter = value.IndexOf((byte)'\\');
            return delimiter >= 0 ? value[..delimiter] : value;
        }

        private static string Text(ReadOnlySpan<byte> value, int maximumLength)
        {
            if (value.Length > maximumLength) { throw new InvalidDataException("DICOM attribute exceeds its prescribed length."); }
            return Encoding.ASCII.GetString(value).TrimEnd('\0', ' ');
        }
    }
}
