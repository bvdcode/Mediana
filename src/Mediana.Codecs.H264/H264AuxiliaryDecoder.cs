// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    internal class H264AuxiliaryDecoder(MediaBufferAllocator allocator, H264DecoderOptions options) : IDisposable
    {
        private readonly H264ReferenceBuffer references = new();
        private H264PictureOrderState order = new();
        private H264SequenceParameterSet? primarySequence;
        private H264SequenceParameterSet? sequence;
        private H264SequenceExtension? alphaMapping;
        private ushort[]? alphaLevels;

        internal static H264SequenceExtension? GetExtension(H264AccessUnit unit, H264SliceHeader primary)
        {
            unit.Configuration.Extensions.TryGetValue(primary.Sequence.Id, out H264SequenceExtension? extension);
            if (extension is not { HasAuxiliaryPicture: true })
            {
                if (unit.AuxiliarySlices is not null)
                {
                    throw new InvalidDataException("The H.264 auxiliary picture has no active sequence extension.");
                }
                return null;
            }
            if (GetUnsupportedReason(primary.Sequence, extension) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            if (unit.AuxiliarySlices is null)
            {
                throw new InvalidDataException("The H.264 access unit is missing its declared auxiliary picture.");
            }
            return extension;
        }

        internal static string? GetUnsupportedReason(H264SequenceParameterSet primary, H264SequenceExtension extension)
        {
            if (!extension.HasAuxiliaryPicture)
            {
                return null;
            }
            if (extension.AuxiliaryFormatId != 1)
            {
                return "H.264 auxiliary output supports straight alpha (aux_format_idc equal to 1).";
            }
            if (extension.Opaque == extension.Transparent)
            {
                return "The H.264 auxiliary sequence does not declare a usable alpha range.";
            }
            if (primary.ChromaFormat == 0)
            {
                return "H.264 auxiliary alpha requires a color primary picture.";
            }
            return null;
        }

        internal static H264SequenceParameterSet CreateMonochromeSequence(H264SequenceParameterSet primary, int bitDepth) =>
            primary with { ChromaFormat = 0, LumaBitDepth = bitDepth, ChromaBitDepth = bitDepth, SeparateColourPlane = false };

        public bool Decode(H264AccessUnit unit, H264SliceHeader primary, H264SequenceExtension extension,
            H264Picture color, CancellationToken cancellationToken)
        {
            if (sequence is null || !ReferenceEquals(primarySequence, primary.Sequence) || sequence.LumaBitDepth != extension.BitDepth)
            {
                primarySequence = primary.Sequence;
                sequence = CreateMonochromeSequence(primarySequence, extension.BitDepth);
            }
            IReadOnlyList<H264SliceRegion> slices = H264SliceHeaders.ReadAuxiliary(unit, primary, sequence, options, cancellationToken);
            foreach (H264SliceRegion slice in slices)
            {
                if (H264Support.GetUnsupportedReason(slice.Header) is string reason)
                {
                    throw new NotSupportedException(reason);
                }
            }
            H264SliceHeader header = slices[0].Header;
            H264PictureOrderState next = order.Advance(header, out H264FrameNumberGap gap);
            if (gap.Count != 0)
            {
                references.AddNonExistingFrames(header, gap, cancellationToken);
            }
            Memory<byte> destination = color.BorrowAlphaDestination();
            bool borrow = extension.UsesNormalizedAlpha;
            H264Picture auxiliary = H264MultiSliceDecoder.Decode(slices, references, next.Current, allocator,
                options.ValidationMode.AllowsRecovery(), cancellationToken, out bool recoveredPadding,
                borrowedLuma: borrow ? destination : default);
            bool stored = false;
            try
            {
                if (borrow)
                {
                    using MediaBuffer colorStorage = color.PublishPixels();
                    using MediaBuffer alphaStorage = colorStorage.Slice(color.AlphaOffset, destination.Length);
                    auxiliary.RetainBorrowedLuma(alphaStorage);
                }
                else
                {
                    NormalizeAlpha(auxiliary.ReadPlane(0), destination.Span, extension, color.Width, cancellationToken);
                }
                references.Store(auxiliary, header, next.Current);
                stored = true;
                order = next;
                return recoveredPadding;
            }
            finally
            {
                if (!stored)
                {
                    auxiliary.Dispose();
                }
            }
        }

        private void NormalizeAlpha(ReadOnlySpan<byte> samples, Span<byte> destination, H264SequenceExtension extension,
            int width, CancellationToken token)
        {
            if (alphaMapping != extension)
            {
                alphaLevels = CreateAlphaLevels(extension);
                alphaMapping = extension;
            }
            ReadOnlySpan<ushort> levels = alphaLevels;
            if (extension.BitDepth == 8)
            {
                for (int row = 0; row < samples.Length; row += width)
                {
                    token.ThrowIfCancellationRequested();
                    for (int x = row; x < row + width; x++)
                    {
                        destination[x] = (byte)levels[samples[x]];
                    }
                }
            }
            else
            {
                ReadOnlySpan<ushort> input = MemoryMarshal.Cast<byte, ushort>(samples);
                Span<ushort> output = MemoryMarshal.Cast<byte, ushort>(destination);
                for (int row = 0; row < input.Length; row += width)
                {
                    token.ThrowIfCancellationRequested();
                    for (int x = row; x < row + width; x++)
                    {
                        output[x] = levels[input[x]];
                    }
                }
            }
        }

        internal static ushort[] CreateAlphaLevels(H264SequenceExtension extension)
        {
            int maximum = (1 << extension.BitDepth) - 1;
            int low = Math.Min(extension.Opaque, extension.Transparent);
            int high = Math.Max(extension.Opaque, extension.Transparent);
            int range = high - low;
            ushort[] levels = new ushort[maximum + 1];
            for (int index = 0; index <= maximum; index++)
            {
                int interpreted = extension.Increment && index > low ? index + 1 : index;
                int opacity = Math.Abs(Math.Clamp(interpreted, low, high) - extension.Transparent);
                levels[index] = (ushort)((opacity * maximum + range / 2) / range);
            }
            return levels;
        }

        public void Dispose() => references.Dispose();
    }
}
