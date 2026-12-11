// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;

namespace Mediana.Codecs.Vp9
{
    internal class Vp9PictureDecoder(MediaBufferAllocator allocator, bool appendAlpha = false, bool reconstructChroma = true) : IDisposable
    {
        private readonly Vp9HeaderState headers = new();
        private readonly Vp9ProbabilityState probabilities = new();
        private readonly Vp9CoefficientCounts coefficients = new();
        private readonly Vp9SymbolCounts symbols = new();
        private readonly Vp9ReferencePictures references = new();
        private WritableMediaBuffer? priorBlocks, currentBlocks;
        private WritableMediaBuffer? segmentIds;
        private Vp9FrameHeader? previous;

        internal (Vp9FrameHeader Header, Vp9Picture Picture) Decode(ReadOnlyMemory<byte> encoded,
            CancellationToken cancellationToken, Vp9Picture? alpha = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Vp9FrameHeader header = Vp9FrameHeader.Parse(encoded.Span, headers);
            int alphaBytes = appendAlpha && header.ShowFrame ? GetAlphaLength(header.Geometry, alpha) : 0;
            if (header.ShowExisting && alphaBytes == 0)
            {
                return (header, references.Get(header.ExistingReference).Retain());
            }
            int sampleCount = checked(header.SuperblockColumns * 64 * header.SuperblockRows * 64);
            if (reconstructChroma)
            {
                int chromaShift = (header.Geometry.SubsamplingX ? 1 : 0) + (header.Geometry.SubsamplingY ? 1 : 0);
                sampleCount = checked(sampleCount + 2 * (sampleCount >> chromaShift));
            }
            int pictureBytes = checked(sampleCount * (header.Geometry.BitDepth == 8 ? 1 : 2));
            if (header.ShowExisting)
            {
                Vp9Picture reference = references.Get(header.ExistingReference);
                using WritableMediaBuffer displayed = allocator.Allocate(checked(pictureBytes + alphaBytes));
                reference.Pixels.Memory.Span[..pictureBytes].CopyTo(displayed.Span);
                CopyAlpha(alpha!, displayed.Span[pictureBytes..]);
                return (header, new(header.Geometry, displayed.Publish()));
            }
            probabilities.Begin(header); coefficients.Clear(); symbols.Clear();
            Vp9CompressedHeader compressed = Vp9CompressedHeader.Parse(encoded.Span.Slice(header.CompressedOffset, header.CompressedLength), header, probabilities.Working);
            int blockBytes = checked(header.SuperblockColumns * 8 * header.SuperblockRows * 8 * Unsafe.SizeOf<Vp9BlockInfo>());
            if (currentBlocks is null || currentBlocks.Memory.Length != blockBytes)
            { currentBlocks?.Dispose(); currentBlocks = null; currentBlocks = allocator.Allocate(blockBytes); }
            bool sameSize = previous is not null && header.Geometry.Width == previous.Geometry.Width && header.Geometry.Height == previous.Geometry.Height;
            if (!sameSize || header.IsIntra || header.ErrorResilient)
            {
                segmentIds?.Dispose();
                segmentIds = null;
            }
            using WritableMediaBuffer output = allocator.Allocate(checked(pictureBytes + alphaBytes));
            using (MediaBufferWorkspace workspace = new(allocator))
            {
                ReadOnlySpan<Vp9BlockInfo> prior = sameSize && !header.ErrorResilient && priorBlocks is not null ? MemoryMarshal.Cast<byte, Vp9BlockInfo>(priorBlocks.Span) : default;
                Span<Vp9BlockInfo> blocks = MemoryMarshal.Cast<byte, Vp9BlockInfo>(currentBlocks.Span);
                if (header.Geometry.BitDepth == 8) { Reconstruct<byte>(encoded, header, compressed, output.Span, workspace, prior, blocks, cancellationToken); }
                else { Reconstruct<ushort>(encoded, header, compressed, output.Span, workspace, prior, blocks, cancellationToken); }
                if (header.Segmentation && header.UpdateSegmentMap)
                {
                    segmentIds ??= allocator.Allocate(blocks.Length);
                    Span<byte> map = segmentIds.Span;
                    for (int i = 0; i < blocks.Length; i++)
                    {
                        map[i] = blocks[i].Segment;
                    }
                }
            }
            if (alphaBytes != 0)
            {
                CopyAlpha(alpha!, output.Span[pictureBytes..]);
            }
            probabilities.End(header, coefficients, symbols); headers.Commit(header);
            (priorBlocks, currentBlocks) = (currentBlocks, priorBlocks); previous = header;
            Vp9Picture picture = new(header.Geometry, output.Publish());
            bool transferred = false;
            try { references.Update(header, picture); transferred = true; return (header, picture); }
            finally { if (!transferred) { picture.Dispose(); } }
        }

        private static int GetAlphaLength(Vp9PictureGeometry color, Vp9Picture? alpha)
        {
            Vp9VideoFormat.ValidateAlphaColorGeometry(color);
            if (alpha is null)
            {
                throw new InvalidDataException("A visible VP9 picture in the alpha representation requires a visible coded alpha picture.");
            }
            if (alpha.Geometry.Width != color.Width || alpha.Geometry.Height != color.Height || alpha.Geometry.BitDepth != color.BitDepth)
            {
                throw new InvalidDataException("The VP9 color and alpha dimensions or sample precision differ.");
            }
            return checked(color.Width * color.Height);
        }

        private static void CopyAlpha(Vp9Picture alpha, Span<byte> destination)
        {
            ReadOnlySpan<byte> luma = alpha.Pixels.Memory.Span;
            int width = alpha.Geometry.Width;
            int stride = alpha.Stride;
            if (width == stride)
            {
                luma[..destination.Length].CopyTo(destination);
                return;
            }
            for (int row = 0; row < alpha.Geometry.Height; row++)
            {
                luma.Slice(row * stride, width).CopyTo(destination[(row * width)..]);
            }
        }

        private void Reconstruct<T>(ReadOnlyMemory<byte> encoded, Vp9FrameHeader header, Vp9CompressedHeader compressed,
            Span<byte> output, MediaBufferWorkspace workspace, ReadOnlySpan<Vp9BlockInfo> prior, Span<Vp9BlockInfo> blocks, CancellationToken cancellationToken) where T : unmanaged, IBinaryInteger<T>
        {
            bool usePreviousMotion = !prior.IsEmpty && previous is not null && previous.ShowFrame && !header.IsIntra;
            ReadOnlySpan<byte> priorSegments = segmentIds is null ? default : segmentIds.Span;
            Vp9ImageDecoder<T> decoder = new(header, headers, compressed, probabilities.Working, output, workspace, coefficients,
                cancellationToken, symbols, references, prior, blocks, usePreviousMotion, priorSegments, reconstructChroma);
            decoder.Decode(encoded[(header.CompressedOffset + header.CompressedLength)..]); decoder.Filter();
        }

        public void Dispose()
        {
            references.Dispose(); priorBlocks?.Dispose(); currentBlocks?.Dispose(); priorBlocks = null; currentBlocks = null;
            segmentIds?.Dispose();
            segmentIds = null;
        }
    }
}
