// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.Av1
{
    internal partial class Av1PictureDecoder
    {
        internal Av1FrameHeader ReadCameraHeader(ReadOnlySpan<byte> encoded, CancellationToken cancellationToken)
        {
            Av1SequenceHeader? sequence = savedSequence;
            Av1FrameUnit unit = Av1FrameUnit.Read(encoded, configuration, ref sequence, cancellationToken);
            if (unit.Type != 3 || unit.Payload.IsEmpty || sequence is not Av1SequenceHeader geometry)
            {
                throw new InvalidDataException("The AV1 camera unit requires a standalone frame header and a sequence configuration.");
            }
            unit.ValidateNoFollowingPictureData(cancellationToken);
            Av1FrameHeader header = Av1FrameHeader.Parse(unit.Payload, geometry, references, separateHeader: true, unit.Layer);
            ValidateCamera(header);
            savedSequence = sequence;
            return header;
        }

        internal Av1TileListFrame DecodeTileList(Av1FrameHeader camera, ReadOnlySpan<byte> encoded,
            IReadOnlyList<Av1StoredPicture> anchors, MediaTimestamp? timestamp, MediaDuration? duration, CancellationToken cancellationToken)
        {
            Av1SequenceHeader? sequence = savedSequence;
            Av1FrameUnit unit = Av1FrameUnit.Read(encoded, configuration, ref sequence, cancellationToken);
            if (unit.Type != 8 || sequence != savedSequence)
            {
                throw new InvalidDataException("An AV1 tile-list unit requires a tile-list OBU and the camera sequence configuration.");
            }
            unit.ValidateNoFollowingPictureData(cancellationToken);
            return camera.Geometry.BitDepth switch
            {
                8 => ComposeTiles<byte>(camera, unit.Payload, anchors, timestamp, duration, cancellationToken),
                10 or 12 => ComposeTiles<ushort>(camera, unit.Payload, anchors, timestamp, duration, cancellationToken),
                _ => throw new InvalidDataException("The AV1 tile-list sample depth is invalid.")
            };
        }

        private static void ValidateCamera(Av1FrameHeader header)
        {
            Av1SequenceHeader geometry = header.Geometry;
            if (header.FrameType != Av1FrameType.Inter || !header.ShowFrame || !header.DisableCdfUpdate ||
                !header.DisableFrameEndUpdate || header.RefreshReferences != 0 || header.Inter.ReferenceMotion ||
                header.Inter.SelectReference || header.Deltas.QuantizerPresent || header.Deltas.FilterPresent ||
                header.Segmentation.TemporalUpdate || header.LoopFilter.Enabled || geometry.Monochrome ||
                geometry.Tools.OrderHintBits != 0 || geometry.SuperResolution || geometry.Cdef ||
                geometry.Restoration || geometry.FilmGrain || geometry.Timing is not null ||
                geometry.Width != geometry.CodedWidth || geometry.Height != geometry.CodedHeight)
            {
                throw new InvalidDataException("The AV1 camera header violates the large-scale tile constraints.");
            }

            Av1TileBounds first = header.Tiles.Bounds(0, geometry);
            int width = first.ColumnEnd - first.ColumnStart;
            int height = geometry.Superblock128 ? 32 : 16;
            if (width % height != 0)
            {
                throw new InvalidDataException("The AV1 camera tile width must align to superblocks.");
            }
            for (int index = 0; index < header.Tiles.Count; index++)
            {
                Av1TileBounds bounds = header.Tiles.Bounds(index, geometry);
                if (bounds.RowEnd - bounds.RowStart != height || bounds.ColumnEnd - bounds.ColumnStart != width)
                {
                    throw new InvalidDataException("The AV1 camera requires uniform tiles one superblock high.");
                }
            }
        }

        private Av1TileListFrame ComposeTiles<T>(Av1FrameHeader camera, ReadOnlySpan<byte> payload,
            IReadOnlyList<Av1StoredPicture> anchors, MediaTimestamp? timestamp, MediaDuration? duration, CancellationToken token)
            where T : unmanaged, IBinaryInteger<T>
        {
            Av1SequenceHeader geometry = camera.Geometry;
            Av1TileBounds first = camera.Tiles.Bounds(0, geometry);
            int tileWidth = (first.ColumnEnd - first.ColumnStart) * 4;
            int tileHeight = (first.RowEnd - first.RowStart) * 4;
            Av1TileListReader list = new(payload);
            Av1SequenceHeader output = geometry with { Width = list.Columns * tileWidth, Height = list.Rows * tileHeight };
            VideoFormat format = new(output.Width, output.Height, Av1VideoFormat.ReadPixelFormat(output),
                Av1VideoFormat.ReadColor(output), new(1, 1));
            PlaneLayout[] layout = format.CreateTightLayout();
            PlaneLayout last = layout[^1];
            using WritableMediaBuffer pixels = allocator.Allocate(checked(last.Offset + last.Stride * last.Height));
            using WritableMediaBuffer tilePixels = allocator.Allocate(geometry.SampleByteCount);
            using WritableMediaBuffer contexts = allocator.Allocate(checked(geometry.ContextCount * Unsafe.SizeOf<Av1BlockContext<T>>()));
            using WritableMediaBuffer motions = allocator.Allocate(checked(geometry.MiRows * geometry.MiColumns * Unsafe.SizeOf<Av1MotionBlock>()));
            using WritableMediaBuffer decoded = allocator.Allocate(geometry.DecodedBlockCount);

            int primary = camera.Inter.PrimaryReference;
            Av1StoredPicture? primaryPicture = primary == Av1InterPrediction.NoPrimaryReference ? null : references.Get(camera.Inter.References[primary]);
            ReadOnlySpan<ushort> initial = primaryPicture is null ? default : MemoryMarshal.Cast<byte, ushort>(primaryPicture.Cdfs.Memory.Span);
            ReadOnlySpan<byte> previousSegments = camera.Segmentation.Enabled && primaryPicture is not null &&
                primaryPicture.Header.Geometry.MiColumns == geometry.MiColumns && primaryPicture.Header.Geometry.MiRows == geometry.MiRows &&
                primaryPicture.SegmentMap is MediaBuffer savedSegments ? savedSegments.Memory.Span : default;
            using WritableMediaBuffer? segments = camera.Segmentation.Enabled && (camera.Segmentation.UpdateMap || previousSegments.IsEmpty)
                ? allocator.Allocate(checked(geometry.MiRows * geometry.MiColumns)) : null;
            Span<ushort> probabilities = stackalloc ushort[Av1DefaultCdfs.Count];
            Span<Av1MotionBlock> motionBlocks = MemoryMarshal.Cast<byte, Av1MotionBlock>(motions.Span);
            int lastSlot = camera.Inter.References[0];
            for (int index = 0; index < list.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                Av1TileListEntry entry = list.ReadTile(out ReadOnlySpan<byte> data);
                if (entry.Anchor >= anchors.Count || entry.Row >= camera.Tiles.Rows || entry.Column >= camera.Tiles.Columns)
                {
                    throw new InvalidDataException("An AV1 tile-list entry is outside the supplied anchors or camera tile grid.");
                }
                Av1StoredPicture anchor = anchors[entry.Anchor];
                ValidateAnchor(geometry, anchor.PixelGeometry);
                int tileIndex = entry.Row * camera.Tiles.Columns + entry.Column;
                Av1TileBounds bounds = camera.Tiles.Bounds(tileIndex, geometry);
                ResetTileBlocks(geometry, bounds, motionBlocks, decoded.Span);
                Av1StoredPicture? previous = references.ExchangeTileReference(lastSlot, anchor);
                try
                {
                    Av1TileDecoder<T> decoder = new(data, geometry, camera, MemoryMarshal.Cast<byte, T>(tilePixels.Span), probabilities,
                        decoded.Span, MemoryMarshal.Cast<byte, Av1BlockContext<T>>(contexts.Span), token, initial, references,
                        motionBlocks, segmentMap: segments is null ? default : segments.Span,
                        previousSegments: previousSegments, tileIndex: tileIndex);
                    decoder.Decode();
                }
                finally
                {
                    references.ExchangeTileReference(lastSlot, previous);
                }
                CopyTile(geometry, bounds, tilePixels.Span, pixels.Span, layout,
                    index % list.Columns * tileWidth, index / list.Columns * tileHeight, Unsafe.SizeOf<T>());
            }
            list.Finish();
            using MediaBuffer composed = pixels.Publish();
            return new(new(format, composed, layout, timestamp, duration), tileWidth, tileHeight, list.Count);
        }

        private static void ResetTileBlocks(Av1SequenceHeader geometry, Av1TileBounds bounds,
            Span<Av1MotionBlock> motionBlocks, Span<byte> decoded)
        {
            int width = bounds.ColumnEnd - bounds.ColumnStart;
            for (int row = bounds.RowStart; row < bounds.RowEnd; row++)
            {
                motionBlocks.Slice(row * geometry.MiColumns + bounds.ColumnStart, width).Clear();
            }
            for (int plane = 0; plane < 3; plane++)
            {
                int shiftX = geometry.PlaneShiftX(plane);
                int shiftY = geometry.PlaneShiftY(plane);
                int columns = geometry.PlaneColumns(plane);
                int offset = geometry.DecodedPlaneOffset(plane) + (bounds.ColumnStart >> shiftX);
                for (int row = bounds.RowStart >> shiftY; row < bounds.RowEnd >> shiftY; row++)
                {
                    decoded.Slice(offset + row * columns, width >> shiftX).Clear();
                }
            }
        }

        private static void ValidateAnchor(Av1SequenceHeader camera, Av1SequenceHeader anchor)
        {
            if (anchor.Width != camera.Width || anchor.Height != camera.Height || anchor.BitDepth != camera.BitDepth ||
                anchor.Monochrome || anchor.ChromaShiftX != camera.ChromaShiftX || anchor.ChromaShiftY != camera.ChromaShiftY)
            {
                throw new InvalidDataException("An AV1 tile anchor must match the camera dimensions, sample depth and chroma sampling.");
            }
        }

        private static void CopyTile(Av1SequenceHeader geometry, Av1TileBounds bounds, ReadOnlySpan<byte> source,
            Span<byte> destination, ReadOnlySpan<PlaneLayout> layout, int x, int y, int sampleBytes)
        {
            for (int plane = 0; plane < layout.Length; plane++)
            {
                int scaleX = geometry.PlaneShiftX(plane);
                int scaleY = geometry.PlaneShiftY(plane);
                int sourceStride = geometry.PlaneStride(plane) * sampleBytes;
                int start = geometry.PlaneOffset(plane) * sampleBytes + ((bounds.RowStart * 4) >> scaleY) * sourceStride +
                    ((bounds.ColumnStart * 4) >> scaleX) * sampleBytes;
                int endWidth = ((bounds.ColumnEnd - bounds.ColumnStart) * 4 >> scaleX) * sampleBytes;
                int rows = (bounds.RowEnd - bounds.RowStart) * 4 >> scaleY;
                PlaneLayout planeLayout = layout[plane];
                int output = planeLayout.Offset + (y >> scaleY) * planeLayout.Stride + (x >> scaleX) * sampleBytes;
                for (int row = 0; row < rows; row++)
                {
                    source.Slice(start + row * sourceStride, endWidth)
                        .CopyTo(destination.Slice(output + row * planeLayout.Stride, endWidth));
                }
            }
        }
    }
}
