// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Entropy;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Vc3
{
    internal static class Vc3UnitDecoder
    {
        internal static void Decode(ReadOnlySpan<byte> unit, Vc3CodingUnitHeader header, Vc3PictureLayout picture,
            Span<byte> pixels, CancellationToken token, bool matte = false)
        {
            ReadOnlySpan<byte> index = unit[Vc3CodingUnitHeader.RowIndexOffset..header.HeaderBytes];
            ReadOnlySpan<byte> payload = unit[header.HeaderBytes..^sizeof(uint)];
            int field = header.Profile.SeparateFields ? header.FieldCountCode - 2 : -1;
            Vc3SampleWriter writer = new(picture, header.Precision, field);
            Vc3BlockReader blocks = new(header);
            ReadOnlySpan<byte> luma = Vc3QuantizationWeights.Luma(header.Profile.QuantizationTable);
            ReadOnlySpan<byte> chroma = Vc3QuantizationWeights.Chroma(header.Profile.QuantizationTable);
            ReadOnlySpan<Vc3BlockPosition> positions = Vc3MacroblockLayout.GetVideo(header.Sampling);
            Span<int> coefficients = stackalloc int[64];
            Span<int> dc = stackalloc int[4];
            Span<ushort> alpha = header.LosslessAlpha ? stackalloc ushort[256] : [];
            int start = ReadIndex(index, 0, payload.Length);
            if (start != 0)
            {
                throw new InvalidDataException("The first VC-3 scanline does not start at the payload origin.");
            }
            for (int row = 0; row < header.RowCount; row++)
            {
                token.ThrowIfCancellationRequested();
                int end = row + 1 == header.RowCount ? payload.Length : ReadIndex(index, row + 1, payload.Length);
                if (end <= start)
                {
                    throw new InvalidDataException("VC-3 scanline offsets must be strictly increasing.");
                }
                MsbBitReader bits = new(payload[start..end]);
                dc.Clear();
                for (int column = 0; column < header.ColumnCount; column++)
                {
                    int control = bits.Read(12);
                    bool fieldMacroblock = header.AdaptiveMacroblocks && (control & 2048) != 0;
                    bool convert = (control & 1) != 0;
                    if (convert && !header.IsRgb)
                    {
                        throw new InvalidDataException("A VC-3 alternate color macroblock requires an RGB picture.");
                    }
                    int scale = (control >> 1) & (header.AdaptiveMacroblocks ? 1023 : 2047);
                    ReadBlocks(ref bits, blocks, writer, positions, dc, coefficients, luma, chroma, pixels,
                        column, row, scale, fieldMacroblock, header.IsRgb, matte);
                    if (convert)
                    {
                        writer.ConvertToRgb(pixels, column, row);
                    }
                }
                if (header.HasAlpha)
                {
                    ReadOnlySpan<byte> alphaWeights = header.Version < 5 && header.Profile.Id is 1271 or 1272 or 1273
                        ? Vc3QuantizationWeights.Luma(11) : luma;
                    ReadAlpha(ref bits, header, blocks, writer, row, dc, coefficients, alphaWeights, pixels, alpha);
                }
                start = end;
            }
        }

        private static void ReadBlocks(ref MsbBitReader bits, Vc3BlockReader reader, Vc3SampleWriter writer,
            scoped ReadOnlySpan<Vc3BlockPosition> positions, scoped Span<int> dc, scoped Span<int> coefficients,
            scoped ReadOnlySpan<byte> luma, scoped ReadOnlySpan<byte> chroma, scoped Span<byte> pixels,
            int column, int row, int scale, bool field, bool rgb, bool matte = false)
        {
            if (scale == 0)
            {
                throw new InvalidDataException("The VC-3 macroblock quantization scale is zero.");
            }
            foreach (Vc3BlockPosition block in positions)
            {
                int channel = block.Channel;
                ReadOnlySpan<byte> weights = channel is 0 or 3 ? luma : chroma;
                ulong nonzero = reader.Read(ref bits, coefficients, ref dc[channel], weights, scale);
                if (matte && channel != 0)
                {
                    continue;
                }
                int plane = matte ? 3 : rgb && channel < 3 ? (channel + 2) % 3 : channel;
                writer.WriteBlock(pixels, column, row, block, field, plane, coefficients, nonzero);
            }
        }

        private static void ReadAlpha(ref MsbBitReader bits, Vc3CodingUnitHeader header, Vc3BlockReader blocks,
            Vc3SampleWriter writer, int row, scoped Span<int> dc, scoped Span<int> coefficients, scoped ReadOnlySpan<byte> luma,
            scoped Span<byte> pixels, scoped Span<ushort> alpha)
        {
            for (int column = 0; column < header.ColumnCount; column++)
            {
                if (header.LosslessAlpha)
                {
                    Vc3AlphaRle.Read(ref bits, alpha, header.Precision);
                    writer.WriteAlpha(pixels, alpha, column, row);
                }
                else
                {
                    int control = bits.Read(12);
                    bool field = header.AdaptiveMacroblocks && (control & 2048) != 0;
                    int scale = (control >> 1) & (header.AdaptiveMacroblocks ? 1023 : 2047);
                    ReadBlocks(ref bits, blocks, writer, Vc3MacroblockLayout.Alpha, dc, coefficients, luma, luma,
                        pixels, column, row, scale, field, rgb: false);
                }
            }
        }

        private static int ReadIndex(ReadOnlySpan<byte> index, int row, int length)
        {
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(index[(row * sizeof(uint))..]);
            if (offset >= length || (offset & 3) != 0)
            {
                throw new InvalidDataException("A VC-3 scanline offset is outside its coding unit or misaligned.");
            }
            return (int)offset;
        }
    }
}
