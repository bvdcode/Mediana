// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.ExceptionServices;
using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    internal static class H264MultiSliceDecoder
    {
        private const int MinimumParallelMacroblocks = 1024;

        public static H264Picture Decode(IReadOnlyList<H264SliceRegion> slices,
            H264ReferenceBuffer references, H264PictureOrder order, MediaBufferAllocator allocator,
            CancellationToken cancellationToken) =>
            Decode(slices, references, order, allocator, false, cancellationToken, out _);

        internal static H264Picture Decode(IReadOnlyList<H264SliceRegion> slices,
            H264ReferenceBuffer references, H264PictureOrder order, MediaBufferAllocator allocator,
            bool allowExtraTrailingData, CancellationToken cancellationToken, out bool recoveredPadding,
            int alphaBitDepth = 0, Memory<byte> borrowedLuma = default)
        {
            recoveredPadding = false;
            H264SliceHeader first = slices[0].Header;
            H264SliceKind storageKind = first.Kind == H264SliceKind.B ? H264SliceKind.B : H264SliceKind.P;
            bool packedResiduals = first.Picture.Cabac && H264CodedBlockFlags.Supports(first.Sequence);
            if (slices.Count > 1)
            {
                for (int index = 1; index < slices.Count; index++)
                {
                    H264SliceHeader header = slices[index].Header;
                    if (header.Kind == H264SliceKind.B)
                    {
                        storageKind = H264SliceKind.B;
                    }
                    packedResiduals &= header.Picture.Cabac;
                }
            }
            H264Picture picture = H264Picture.CreateForCoding(first.Sequence, allocator, storageKind, first.Structure, packedResiduals,
                alphaBitDepth, borrowedLuma);
            bool complete = false;
            try
            {
                if (H264SliceMap.IsRequired(slices))
                {
                    picture.SliceMap = H264SliceMap.Create(slices, allocator, cancellationToken);
                }
                if (slices.Count == 1)
                {
                    H264SliceRegion region = slices[0];
                    H264BidirectionalReferences lists = GetReferences(references, region.Header, order);
                    picture.CaptureReferences(region.Header.FirstMacroblock, lists.L0, lists.L1);
                    picture.FirstMacroblock = region.Header.FirstMacroblock;
                    recoveredPadding = DecodeSlice(region, lists, order, picture, allocator, cancellationToken,
                        allowExtraTrailingData, sharedSyntax: default);
                }
                else
                {
                    H264BidirectionalReferences[] sliceReferences = new H264BidirectionalReferences[slices.Count];
                    for (int index = 0; index < slices.Count; index++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        H264SliceHeader header = slices[index].Header;
                        H264BidirectionalReferences lists = GetReferences(references, header, order);
                        sliceReferences[index] = lists;
                        picture.CaptureReferences(header.FirstMacroblock, lists.L0, lists.L1);
                    }
                    if (picture.SliceMap is null && SupportsParallelReconstruction(slices, first))
                    {
                        recoveredPadding = DecodeInParallel(slices, sliceReferences, picture, order, allocator,
                            allowExtraTrailingData, cancellationToken);
                    }
                    else
                    {
                        for (int index = 0; index < slices.Count; index++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            H264SliceRegion region = slices[index];
                            picture.FirstMacroblock = region.Header.FirstMacroblock;
                            recoveredPadding |= DecodeSlice(region, sliceReferences[index], order, picture, allocator,
                                cancellationToken, allowExtraTrailingData, index);
                        }
                    }
                }
                picture.EndSliceReconstruction();
                H264Deblocking.Apply(picture, slices, cancellationToken);
                complete = true;
                return picture;
            }
            finally
            {
                if (!complete)
                {
                    picture.Dispose();
                }
            }
        }

        private static bool SupportsParallelReconstruction(IReadOnlyList<H264SliceRegion> slices, H264SliceHeader first)
        {
            if (slices.Count < 2 || Environment.ProcessorCount < 2 || first.Structure != H264PictureStructure.Frame ||
                first.Layout.MacroblockCount < MinimumParallelMacroblocks)
            {
                return false;
            }
            int rowSize = first.Sequence.WidthInMbs * (first.Layout.MacroblockAdaptiveFrameField ? 2 : 1);
            // Keep each MBAFF pair row with one worker, including its shared field flags.
            for (int index = 0; index < slices.Count; index++)
            {
                H264SliceHeader header = slices[index].Header;
                if (header.Kind is not (H264SliceKind.I or H264SliceKind.P or H264SliceKind.B) ||
                    header.FirstMacroblock % rowSize != 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool DecodeInParallel(IReadOnlyList<H264SliceRegion> slices, H264BidirectionalReferences[] references,
            H264Picture picture, H264PictureOrder order, MediaBufferAllocator allocator, bool allowExtraTrailingData,
            CancellationToken token)
        {
            // The slice ranges partition all four syntax planes by macroblock address.
            bool hasCabac = false;
            for (int index = 0; index < slices.Count; index++)
            {
                if (slices[index].Header.Picture.Cabac)
                {
                    hasCabac = true;
                    break;
                }
            }
            using WritableMediaBuffer? syntax = hasCabac
                ? H264CabacMacroblockState.Allocate(picture, allocator) : null;
            Memory<byte> sharedSyntax = syntax?.Memory ?? default;
            int[] queue = new int[slices.Count];
            for (int index = 0; index < queue.Length; index++)
            {
                queue[index] = index;
            }
            for (int index = 1; index < queue.Length; index++)
            {
                int current = queue[index];
                int currentLength = slices[current].Payload.Length;
                int position = index;
                while (position > 0 && slices[queue[position - 1]].Payload.Length < currentLength)
                {
                    queue[position] = queue[position - 1];
                    position--;
                }
                queue[position] = current;
            }
            int workers = Math.Min(Environment.ProcessorCount, slices.Count);
            int next = -1;
            int recoveredPadding = 0;
            try
            {
                Parallel.For(0, workers, new ParallelOptions
                {
                    CancellationToken = token,
                    MaxDegreeOfParallelism = workers
                }, _ =>
                {
                    int position;
                    while ((position = Interlocked.Increment(ref next)) < queue.Length)
                    {
                        token.ThrowIfCancellationRequested();
                        int index = queue[position];
                        H264SliceRegion region = slices[index];
                        using H264Picture view = picture.BorrowSlice(region.Header.FirstMacroblock);
                        if (DecodeSlice(region, references[index], order, view, allocator, token, allowExtraTrailingData, index, sharedSyntax))
                        {
                            Interlocked.Exchange(ref recoveredPadding, 1);
                        }
                    }
                });
            }
            catch (AggregateException failure) when (failure.InnerExceptions.Count == 1 ||
                failure.InnerExceptions.All(static error => error is InvalidDataException))
            {
                ExceptionDispatchInfo.Throw(failure.InnerExceptions[0]);
                throw;
            }
            return recoveredPadding != 0;
        }

        private static bool DecodeSlice(H264SliceRegion region, H264BidirectionalReferences lists, H264PictureOrder order,
            H264Picture picture, MediaBufferAllocator allocator, CancellationToken token, bool allowExtraTrailingData = false, int sliceIndex = 0,
            Memory<byte> sharedSyntax = default)
        {
            H264SliceHeader header = region.Header;
            H264BitReader bits = region.CreatePayloadReader();
            if (header.Picture.Cabac)
            {
                return H264CabacPictureDecoder.DecodeSlice(ref bits, header, lists, order, picture, region.EndMacroblock,
                    allocator, token, allowExtraTrailingData, sharedSyntax);
            }
            else if (header.Kind == H264SliceKind.B)
            {
                H264BidirectionalPictureDecoder.DecodeSlice(ref bits, header, lists, order, picture, region.EndMacroblock, token, sliceIndex);
            }
            else
            {
                H264PictureDecoder.DecodeSlice(ref bits, header, lists.L0, picture, region.EndMacroblock, token, sliceIndex);
            }
            return false;
        }

        public static H264BidirectionalReferences GetReferences(H264ReferenceBuffer references,
            H264SliceHeader header, H264PictureOrder order) => header.Kind switch
            {
                H264SliceKind.B => references.GetBidirectionalLists(header, order),
                H264SliceKind.I or H264SliceKind.P or H264SliceKind.Sp or H264SliceKind.Si => new(references.GetList0(header), []),
                _ => throw new NotSupportedException("The H.264 slice kind has no supported reference list.")
            };
    }
}
