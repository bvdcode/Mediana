// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Hevc
{
    internal class HevcSliceDecoder
    {
        private readonly HevcCabacReader reader;
        private readonly QuantizationGroup quantization;
        private readonly CodingTreeDecoder tree;
        private readonly BlockReconstructor reconstruction;
        private readonly SaoFilter sao;
        private readonly HevcTileLayout tiles;
        private readonly int ctbSize;
        private readonly int qp;
        private readonly bool wavefront;

        public HevcSliceDecoder(HevcSliceHeader slice, HevcCabacReader reader, DecodedPicture picture,
            CodingBlockMap blocks, SaoFilter sao, ReconstructionWorkspace workspace, HevcInterPredictionDecoder? prediction = null)
        {
            this.reader = reader;
            this.sao = sao;
            PictureParameters parameters = slice.Picture;
            tiles = parameters.Tiles;
            wavefront = parameters.EntropyCodingSync;
            ctbSize = 1 << parameters.Sequence.Log2Ctb;
            qp = slice.Qp;
            quantization = new QuantizationGroup(slice, reader, blocks);
            tree = new CodingTreeDecoder(slice, reader, blocks, quantization, prediction);
            ResidualDecoder residual = new(reader, parameters.TransformSkip, parameters.SignDataHiding, parameters.Sequence.ChromaFormat == 3);
            reconstruction = new BlockReconstructor(picture, residual, parameters, quantization, workspace, blocks, blocks.Partitions);
        }

        public void DecodeSegment(HevcSliceHeader segment, CancellationToken cancellationToken)
        {
            int start = segment.StartCtbAddressTs;
            int end = segment.EndCtbAddressTs;
            if (segment.IsDependent)
            {
                if (tiles.StartsSubstream(segment.StartCtbAddress, wavefront))
                {
                    StartSubstream(segment.StartCtbAddress, segment.Reader);
                }
                else
                {
                    reader.ContinueSlice(segment.Reader);
                }
            }

            int nextSubstream = 1;
            for (int address = start; address < end; address++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int raster = tiles.ToRaster(address);
                if (address != start && tiles.StartsSubstream(raster, wavefront))
                {
                    if (nextSubstream >= segment.EntropySubstreams.Count)
                    {
                        throw new InvalidDataException("Missing HEVC tile or wavefront entry point.");
                    }
                    StartSubstream(raster, new BitReader(segment.EntropySubstreams[nextSubstream++]));
                }
                int column = raster % tiles.Columns;
                int row = raster / tiles.Columns;
                sao.ReadCtb(column, row, reader);
                tree.DecodeCtb(column * ctbSize, row * ctbSize, reconstruction, address + 1 == end);
            }
        }

        private void StartSubstream(int rasterAddress, BitReader stream)
        {
            if (tiles.StartsTile(rasterAddress))
            {
                reader.StartTile(stream, qp);
            }
            else
            {
                reader.StartWavefrontRow(stream, qp);
            }
            quantization.ResetPredictor();
        }
    }
}
