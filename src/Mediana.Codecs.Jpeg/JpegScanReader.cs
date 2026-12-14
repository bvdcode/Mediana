// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.Jpeg
{
    internal static class JpegScanReader
    {
        internal static void Read(ReadOnlySpan<byte> header, JpegMarkerReader reader, JpegDocument image,
            MediaBufferAllocator? allocator, int restartInterval, CancellationToken token)
        {
            if (header.Length < 4 || header[0] is < 1 or > 4 || header.Length != 4 + header[0] * 2 || image.Components.Count == 0)
            {
                throw new InvalidDataException("JPEG scan header is invalid or precedes its frame.");
            }
            int count = header[0];
            JpegScanParameters scan = new(header[^3], header[^2], header[^1] >> 4, header[^1] & 15);
            if (image.Lossless)
            {
                if (scan.First is < 1 or > 7 || scan.Last != 0 || scan.High != 0 || scan.Low >= image.Precision)
                { throw new InvalidDataException("Invalid lossless JPEG predictor or point transform."); }
            }
            else { scan.Validate(image.Progressive, count); }
            Span<int> indices = stackalloc int[4];
            Span<int> dcTables = stackalloc int[4];
            Span<JpegScanComponent> selected = [default, default, default, default];
            int blocks = 0;
            for (int i = 0; i < count; i++)
            {
                int componentIndex = -1;
                for (int j = 0; j < image.Components.Count; j++)
                {
                    if (image.Components[j].Id == header[1 + i * 2])
                    {
                        componentIndex = j;
                    }
                }
                if (componentIndex < 0 || (i != 0 && componentIndex <= indices[i - 1]) ||
                    (!image.Progressive && image.Components[componentIndex].Decoded))
                {
                    throw new InvalidDataException("JPEG scan selects an unknown, repeated or already decoded component.");
                }
                JpegComponent component = image.Components[componentIndex];
                indices[i] = componentIndex;
                int dc = header[2 + i * 2] >> 4;
                int ac = header[2 + i * 2] & 15;
                if (dc > 3 || ac > 3 || image.Lossless && ac != 0)
                {
                    throw new InvalidDataException("JPEG scan Huffman table selectors are invalid.");
                }
                dcTables[i] = dc;
                JpegHuffmanTable? dcTable = !image.Progressive || (scan.First == 0 && scan.High == 0)
                    ? image.GetHuffman(dc) : null;
                if (!image.Lossless)
                {
                    JpegHuffmanTable? acTable = !image.Progressive || scan.First != 0 ? image.GetHuffman(ac + 4) : null;
                    selected[i] = new(component, dcTable, acTable, image.GetQuantization(component),
                        count > 1 ? component.Horizontal : 1, count > 1 ? component.Vertical : 1, 8 / component.Reduction);
                }
                if (image.Progressive)
                {
                    component.Progression!.Validate(scan);
                    image.LockQuantization(component);
                }
                blocks += component.Horizontal * component.Vertical;
            }
            if (count > 1 && blocks > 10)
            {
                throw new InvalidDataException("JPEG interleaved scan exceeds ten blocks per MCU.");
            }
            if (allocator is not null && image.Lossless)
            {
                JpegLosslessScan.Decode(reader, image, indices[..count], dcTables, scan, restartInterval, allocator, token);
            }
            else if (allocator is not null)
            {
                Decode(reader, image, selected[..count], scan, restartInterval, token);
            }
            else
            {
                reader.SkipEntropy();
            }
            foreach (int index in indices[..count])
            {
                JpegComponent component = image.Components[index];
                component.Progression?.Complete(scan);
                if (!image.Progressive || scan.First == 0)
                {
                    component.Decoded = true;
                }
            }
        }

        private static void Decode(JpegMarkerReader reader, JpegDocument image, ReadOnlySpan<JpegScanComponent> selected,
            JpegScanParameters scan, int interval, CancellationToken token)
        {
            bool interleaved = selected.Length > 1;
            JpegComponent first = selected[0].Component;
            int columns;
            int rows;
            if (interleaved)
            {
                columns = (image.Width + image.MaximumHorizontal * 8 - 1) / (image.MaximumHorizontal * 8);
                rows = (image.Height + image.MaximumVertical * 8 - 1) / (image.MaximumVertical * 8);
            }
            else
            {
                columns = (first.Width + 7) / 8;
                rows = (first.Height + 7) / 8;
            }
            JpegEntropyReader bits = new(reader.Encoded.Span, reader.Position);
            Span<int> predictors = stackalloc int[4];
            predictors.Clear();
            Span<int> coefficients = stackalloc int[64];
            JpegInverseTransform transform = new(stackalloc double[JpegInverseTransform.WorkspaceSize]);
            int restart = 0;
            int endOfBands = 0;
            int total = checked(columns * rows);
            for (int mcu = 0; mcu < total; mcu++)
            {
                token.ThrowIfCancellationRequested();
                if (interval != 0 && mcu != 0 && mcu % interval == 0)
                {
                    bits.Align();
                    reader.Position = bits.Position;
                    if (reader.NextMarker() != 208 + restart)
                    {
                        throw new InvalidDataException("JPEG restart marker is missing or out of sequence.");
                    }
                    restart = (restart + 1) & 7;
                    predictors.Clear();
                    bits = new(reader.Encoded.Span, reader.Position);
                }
                int row = Math.DivRem(mcu, columns, out int column);
                for (int i = 0; i < selected.Length; i++)
                {
                    ref readonly JpegScanComponent data = ref selected[i];
                    JpegComponent component = data.Component;
                    int horizontal = data.Horizontal;
                    int vertical = data.Vertical;
                    int[] quantization = data.Quantization;
                    JpegHuffmanTable? dc = data.Dc;
                    JpegHuffmanTable? ac = data.Ac;
                    for (int y = 0; y < vertical; y++)
                    {
                        for (int x = 0; x < horizontal; x++)
                        {
                            int blockX = column * horizontal + x;
                            int blockY = row * vertical + y;
                            if (image.Progressive)
                            {
                                int remaining = total - mcu;
                                if (interval != 0)
                                {
                                    remaining = Math.Min(remaining, interval - mcu % interval);
                                }
                                JpegProgressiveBlock.Decode(ref bits, dc, ac, scan, ref predictors[i], ref endOfBands,
                                    remaining, component.Progression!.Block(blockX, blockY, component.Stride));
                            }
                            else
                            {
                                bool hasAc = JpegSequentialBlock.Decode(ref bits, dc!, ac!, ref predictors[i], coefficients);
                                int size = data.BlockSize;
                                Span<byte> output = component.Samples.Span[(blockY * size * component.SampleStride + blockX * size)..];
                                if (hasAc)
                                {
                                    transform.Write(coefficients, quantization, output, component.SampleStride, component.Reduction);
                                }
                                else
                                {
                                    JpegInverseTransform.WriteConstant(predictors[i] * quantization[0], output, component.SampleStride, size);
                                }
                            }
                        }
                    }
                }
            }
            bits.Align();
            reader.Position = bits.Position;
            if (interval != 0 && total % interval == 0)
            {
                image.RecoverFinalRestart(restart);
            }
        }

    }
}
