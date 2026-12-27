// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Codecs.Jpeg
{
    internal class JpegDocument(ReadOnlyMemory<byte> encoded, JpegDecodeOptions options, JpegColorSpace? sourceColorSpace,
        SampleAspectRatio? sampleAspectRatio, CancellationToken token, int reduction = 1, bool fixedMotionHuffmanTables = false,
        int? maximumPixels = null, int? maximumMarkers = null, JpegHuffmanTable?[]? reusableTables = null) : IDisposable
    {
        private readonly JpegMarkerReader reader = new(encoded, maximumMarkers ?? options.MaximumMarkers, token);
        private readonly int[][] quantization = new int[4][];
        private readonly bool[] wideQuantization = new bool[4];
        private readonly bool[] lockedQuantization = new bool[4];
        private readonly JpegHuffmanTable?[] huffman = new JpegHuffmanTable[8];
        private JpegComponent[] components = [];
        private WritableMediaBuffer? sampleStorage;
        private readonly JpegMetadata metadata = new(options.ContainerExifOrientation, options.ContainerColorSpace);
        private int restartInterval;
        private byte frameMarker;
        internal int BytesConsumed => reader.Position;
        internal int MarkersRead => reader.MarkersRead;
        internal int Width { get; private set; }
        internal int Height { get; private set; }
        internal int MaximumHorizontal { get; private set; }
        internal int MaximumVertical { get; private set; }
        internal IReadOnlyList<JpegComponent> Components => components;
        internal JpegSampleLayout Samples => new((Width + reduction - 1) / reduction, (Height + reduction - 1) / reduction,
            MaximumHorizontal, MaximumVertical, components);
        internal JpegMetadata Metadata => metadata;
        internal bool Progressive => frameMarker == 194;
        internal bool Lossless => frameMarker == 195;
        internal int Precision { get; private set; }
        internal IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

        private void AddWarning(string warning) => Warnings = Array.AsReadOnly<string>([.. Warnings, warning]);

        internal void RecoverFinalRestart(int expected)
        {
            ReadOnlySpan<byte> remaining = reader.Encoded.Span[reader.Position..];
            if (options.ValidationMode.AllowsRecovery() && remaining.Length == 4 && remaining[0] == 255 && remaining[1] == 208 + expected
                && remaining[2] == 255 && remaining[3] == 217)
            {
                reader.NextMarker();
                AddWarning("Ignored a redundant final JPEG restart marker immediately before EOI.");
            }
        }

        private void ValidateEndOfImage()
        {
            ReadOnlySpan<byte> tail = encoded.Span[reader.Position..];
            if (tail.IsEmpty) { return; }
            if (!options.AllowTrailingZeroPadding || tail.Length > 2 || tail.ContainsAnyExcept((byte)0))
            {
                throw new InvalidDataException("JPEG contains bytes after EOI.");
            }
            AddWarning("Ignored zero padding after JPEG EOI.");
        }

        internal void Read(MediaBufferAllocator? allocator, bool componentSamples = false, bool embedded = false, ImageDecodeRequest? resolution = null, bool inspectMetadata = true)
        {
            token.ThrowIfCancellationRequested();
            if (encoded.Length > options.MaximumEncodedBytes)
            {
                throw new InvalidDataException("JPEG exceeds MaximumEncodedBytes.");
            }
            if (reader.NextMarker() != 216)
            {
                throw new InvalidDataException("JPEG must begin with SOI.");
            }
            while (true)
            {
                byte marker = reader.NextMarker();
                if (marker == 217)
                {
                    if (components.Length == 0 || components.Any(component => !component.Decoded))
                    {
                        throw new InvalidDataException("JPEG ends before every component has been scanned.");
                    }
                    if (!embedded) { ValidateEndOfImage(); }
                    if (!componentSamples)
                    {
                        metadata.Validate(components, sourceColorSpace, sampleAspectRatio, allocator is not null, options.ChromaConflictPolicy);
                        if (metadata.UsedJfifChromaPosition)
                        {
                            AddWarning("JPEG JFIF and Exif chroma positions conflict; using centered JFIF chroma positioning.");
                        }
                    }
                    if (metadata.HasNonstandardJfif)
                    {
                        AddWarning("JPEG JFIF fields are nonstandard; using the declared color convention and the available density ratio.");
                    }
                    if (metadata.HasUnalignedExifOffsets)
                    {
                        AddWarning("JPEG Exif contains unaligned offsets; reading values at their declared byte positions.");
                    }
                    if (Progressive && allocator is not null)
                    {
                        foreach (JpegComponent component in components)
                        {
                            component.Progression!.Reconstruct(component, GetQuantization(component), token);
                        }
                    }
                    return;
                }
                if (marker is 216 or 1 or >= 208 and <= 215)
                {
                    throw new InvalidDataException("Unexpected standalone JPEG marker.");
                }
                ReadOnlySpan<byte> segment = reader.ReadSegment();
                ReadSegment(marker, segment, allocator, resolution, componentSamples, inspectMetadata);
            }
        }

        private void ReadSegment(byte marker, ReadOnlySpan<byte> segment, MediaBufferAllocator? allocator,
            ImageDecodeRequest? resolution, bool componentSamples, bool inspectMetadata)
        {
            switch (marker)
            {
                case 192:
                case 193:
                case 194:
                case 195:
                    ReadFrame(marker, segment, allocator, resolution, componentSamples);
                    break;
                case 196:
                    ReadHuffman(segment);
                    break;
                case 219:
                    ReadQuantization(segment);
                    break;
                case 221:
                    if (segment.Length != 2)
                    {
                        throw new InvalidDataException("JPEG DRI length is invalid.");
                    }
                    restartInterval = BinaryPrimitives.ReadUInt16BigEndian(segment);
                    break;
                case 218:
                    JpegScanReader.Read(segment, reader, this, allocator, restartInterval, token);
                    break;
                case >= 224 and <= 239:
                    if (!componentSamples || marker == 238)
                    {
                        metadata.Read(marker, encoded.Slice(reader.Position - segment.Length, segment.Length), options, token);
                        if (allocator is null && inspectMetadata)
                        {
                            metadata.Inspect(marker, encoded.Slice(reader.Position - segment.Length, segment.Length), token);
                        }
                    }
                    break;
                case 254:
                    if (allocator is null && inspectMetadata)
                    {
                        metadata.Inspect(marker, encoded.Slice(reader.Position - segment.Length, segment.Length), token);
                    }
                    break;
                case 220:
                    throw new NotSupportedException("JPEG deferred image height (DNL) is not supported.");
                default:
                    throw new NotSupportedException($"JPEG marker 0xFF{marker:X2} is not supported.");
            }
        }

        internal byte? ReadFramePrefix()
        {
            if (encoded.Length < 2) { return null; }
            if (reader.NextMarker() != 216) { throw new InvalidDataException("JPEG must begin with SOI."); }
            while (reader.Position < encoded.Length)
            {
                ReadOnlySpan<byte> remaining = encoded.Span[reader.Position..];
                if (remaining.IndexOfAnyExcept((byte)255) < 0) { return null; }
                byte marker = reader.NextMarker();
                if (marker is 217 or 218) { return null; }
                remaining = encoded.Span[reader.Position..];
                if (remaining.Length < 2 || BinaryPrimitives.ReadUInt16BigEndian(remaining) > remaining.Length) { return null; }
                ReadOnlySpan<byte> segment = reader.ReadSegment();
                if (marker is 192 or 193 or 194)
                {
                    ReadFrame(marker, segment, null);
                    return marker;
                }
            }
            return null;
        }

        internal int[] GetQuantization(JpegComponent component)
        {
            int[]? values = quantization[component.Quantization];
            if (values is null)
            {
                throw new InvalidDataException("JPEG component refers to an undefined quantization table.");
            }
            if (frameMarker == 192 && wideQuantization[component.Quantization])
            {
                throw new InvalidDataException("Baseline JPEG requires 8-bit quantization tables.");
            }
            return values;
        }

        internal JpegHuffmanTable GetHuffman(int index)
        {
            if (frameMarker == 192 && (index & 3) > 1)
            {
                throw new InvalidDataException("Baseline JPEG requires Huffman table selectors zero or one.");
            }
            return huffman[index] ?? (fixedMotionHuffmanTables
                ? Avi1JpegHuffmanTables.Get(index)
                : throw new InvalidDataException("JPEG scan refers to an undefined Huffman table."));
        }

        internal void LockQuantization(JpegComponent component) => lockedQuantization[component.Quantization] = true;

        internal JpegSampleLayout TakeSamples(out MediaBuffer storage)
        {
            JpegSampleLayout result = Samples;
            storage = (sampleStorage ?? throw new InvalidOperationException("The JPEG has no decoded sample storage.")).Publish();
            sampleStorage = null;
            components = [];
            return result;
        }

        public void Dispose()
        {
            foreach (JpegComponent? component in components)
            {
                component?.Progression?.Dispose();
            }
            sampleStorage?.Dispose();
            sampleStorage = null;
        }

        internal void ReadFrame(byte marker, ReadOnlySpan<byte> segment, MediaBufferAllocator? allocator, ImageDecodeRequest? resolution = null, bool componentSamples = false)
        {
            if (frameMarker != 0 || segment.Length < 6)
            {
                throw new InvalidDataException("JPEG frame header is duplicated or truncated.");
            }
            if (fixedMotionHuffmanTables && marker != 192)
            {
                throw new NotSupportedException("AVI1 Motion JPEG requires baseline sequential JPEG.");
            }
            Precision = segment[0];
            if (marker == 195)
            {
                if (Precision is < 2 or > 16) { throw new InvalidDataException("Invalid lossless JPEG sample precision."); }
                if (componentSamples && Precision != 8) { throw new NotSupportedException("The native component API requires 8-bit JPEG samples."); }
                if (reduction != 1) { throw new NotSupportedException("DCT reduction is unavailable for predictive JPEG components."); }
            }
            else if (Precision != 8)
            {
                throw new NotSupportedException("JPEG decoding currently requires 8-bit sample precision.");
            }
            Height = BinaryPrimitives.ReadUInt16BigEndian(segment[1..]);
            Width = BinaryPrimitives.ReadUInt16BigEndian(segment[3..]);
            if (Height == 0)
            {
                throw new NotSupportedException("JPEG deferred image height (DNL) is not supported.");
            }
            if (Width == 0 || (long)Width * Height > (maximumPixels ?? options.MaximumPixels))
            {
                throw new InvalidDataException("JPEG dimensions are invalid or exceed MaximumPixels.");
            }
            int count = segment[5];
            if (segment.Length != 6 + count * 3 || count == 0)
            {
                throw new InvalidDataException("JPEG frame component count or length is invalid.");
            }
            if (count is not (1 or 3 or 4))
            {
                throw new NotSupportedException("JPEG decoding requires grayscale, three-component or four-component color.");
            }
            if (resolution is not null && marker != 195)
            {
                bool swap = metadata.Orientation.SwapsAxes;
                int factor = resolution.GetMaximumReduction(swap ? Height : Width, swap ? Width : Height);
                // An Exif segment after SOF may still exchange the display axes.
                if (!metadata.HasExif && resolution.PreferredWidth != resolution.PreferredHeight)
                {
                    factor = Math.Min(factor, resolution.GetMaximumReduction(swap ? Width : Height, swap ? Height : Width));
                }
                // A DC-only sample spans a whole block. Keep AC detail until the final filter
                // can combine at least two such samples along the requested axis.
                reduction = factor switch { >= 16 => 8, >= 4 => 4, >= 2 => 2, _ => 1 };
            }
            components = new JpegComponent[count];
            for (int i = 0; i < count; i++)
            {
                int offset = 6 + i * 3;
                byte id = segment[offset];
                int horizontal = segment[offset + 1] >> 4;
                int vertical = segment[offset + 1] & 15;
                int table = segment[offset + 2];
                if (horizontal is < 1 or > 4 || vertical is < 1 or > 4 || table > 3 || marker == 195 && table != 0)
                {
                    throw new InvalidDataException("JPEG sampling factors or quantization selector are invalid.");
                }
                for (int j = 0; j < i; j++)
                {
                    if (components[j].Id == id)
                    {
                        throw new InvalidDataException("JPEG frame component identifiers must be unique.");
                    }
                }
                components[i] = new(id, horizontal, vertical, table, reduction);
                MaximumHorizontal = Math.Max(MaximumHorizontal, horizontal);
                MaximumVertical = Math.Max(MaximumVertical, vertical);
            }
            frameMarker = marker;
            int unit = Lossless ? 1 : 8;
            int mcuColumns = (Width + MaximumHorizontal * unit - 1) / (MaximumHorizontal * unit);
            int mcuRows = (Height + MaximumVertical * unit - 1) / (MaximumVertical * unit);
            int sampleBytes = 0;
            bool fullCoverage = true;
            foreach (JpegComponent component in components)
            {
                component.Width = (Width * component.Horizontal + MaximumHorizontal - 1) / MaximumHorizontal;
                component.Height = (Height * component.Vertical + MaximumVertical - 1) / MaximumVertical;
                component.Stride = checked(mcuColumns * component.Horizontal * unit);
                component.PaddedHeight = checked(mcuRows * component.Vertical * unit);
                // Separate scans cover only units touching the component. Additional MCU
                // padding can stay unwritten, so those planes require cleared storage.
                fullCoverage &= component.Stride - component.Width < unit && component.PaddedHeight - component.Height < unit;
                component.SampleWidth = (component.Width + reduction - 1) / reduction;
                component.SampleHeight = (component.Height + reduction - 1) / reduction;
                component.SampleStride = component.Stride / reduction;
                component.SamplePaddedHeight = component.PaddedHeight / reduction;
                component.SampleOffset = sampleBytes;
                sampleBytes = checked(sampleBytes + component.SampleStride * component.SamplePaddedHeight);
                if (Progressive)
                {
                    component.Progression = new(allocator, checked(component.Stride * component.PaddedHeight));
                }
            }
            if (allocator is not null)
            {
                sampleStorage = fullCoverage ? allocator.AllocateForOverwrite(sampleBytes) : allocator.Allocate(sampleBytes);
                foreach (JpegComponent component in components)
                {
                    component.Samples = sampleStorage.Memory.Slice(component.SampleOffset,
                        checked(component.SampleStride * component.SamplePaddedHeight));
                }
            }
        }

        private void ReadQuantization(ReadOnlySpan<byte> segment)
        {
            if (segment.IsEmpty)
            {
                throw new InvalidDataException("JPEG DQT has no tables.");
            }
            while (!segment.IsEmpty)
            {
                int precision = segment[0] >> 4;
                int index = segment[0] & 15;
                int bytes = 64 * (precision + 1);
                if (precision > 1 || index > 3 || segment.Length < bytes + 1)
                {
                    throw new InvalidDataException("JPEG quantization table precision, index or extent is invalid.");
                }
                int[] table = new int[64];
                for (int i = 0; i < 64; i++)
                {
                    int value = precision == 0 ? segment[1 + i] : BinaryPrimitives.ReadUInt16BigEndian(segment[(1 + i * 2)..]);
                    if (value == 0)
                    {
                        throw new InvalidDataException("JPEG quantization values must be nonzero.");
                    }
                    table[JpegTransform.Zigzag[i]] = value;
                }
                if (lockedQuantization[index] && !table.AsSpan().SequenceEqual(quantization[index]))
                {
                    throw new InvalidDataException("JPEG quantization tables cannot change between progressive scans of a component.");
                }
                quantization[index] = table;
                wideQuantization[index] = precision == 1;
                segment = segment[(bytes + 1)..];
            }
        }

        private void ReadHuffman(ReadOnlySpan<byte> segment)
        {
            if (segment.IsEmpty)
            {
                throw new InvalidDataException("JPEG DHT has no tables.");
            }
            while (!segment.IsEmpty)
            {
                if (segment.Length < 17 || (segment[0] >> 4) > 1 || (segment[0] & 15) > 3)
                {
                    throw new InvalidDataException("JPEG Huffman table selector or header is invalid.");
                }
                int count = 0;
                for (int i = 1; i <= 16; i++)
                {
                    count += segment[i];
                }
                if (count > 256 || segment.Length - 17 < count)
                {
                    throw new InvalidDataException("JPEG Huffman table symbols exceed the segment.");
                }
                int index = (segment[0] >> 4) * 4 + (segment[0] & 15);
                ReadOnlySpan<byte> lengths = segment.Slice(1, 16);
                ReadOnlySpan<byte> values = segment.Slice(17, count);
                if (reusableTables?[index] is JpegHuffmanTable table)
                {
                    table.Define(lengths, values);
                }
                else
                {
                    table = new(lengths, values);
                    if (reusableTables is not null) { reusableTables[index] = table; }
                }
                // Only DHT markers in this picture make tables available to its scans.
                huffman[index] = table;
                segment = segment[(17 + count)..];
            }
        }
    }
}
