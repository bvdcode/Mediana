// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.ExceptionServices;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal static class H264ParallelSliceEncoder
    {
        public static MediaBuffer? Encode(VideoFrame input, H264Picture target, H264Picture? reference,
            bool keyFrame, int frameNumber, int idrId, int quantizer, MediaBufferAllocator allocator,
            H264EncoderOptions options, int maximumBytes, out int length, CancellationToken token,
            H264MotionReference? interpolation)
        {
            int boundary = target.Height / 32 * 16;
            MediaBuffer? first = null;
            MediaBuffer? second = null;
            int firstLength = 0;
            int secondLength = 0;
            try
            {
                try
                {
                    Parallel.Invoke(new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 2 },
                        () => first = EncodeRows(new(0, boundary), out firstLength),
                        () => second = EncodeRows(new(boundary, target.Height), out secondLength));
                }
                catch (AggregateException failure) when (failure.InnerExceptions.Count == 1 ||
                    failure.InnerExceptions.All(static error => error is MediaMemoryLimitException))
                {
                    ExceptionDispatchInfo.Throw(failure.InnerExceptions[0]);
                    throw;
                }
                length = checked(firstLength + secondLength);
                if (first is null || second is null || length > maximumBytes)
                {
                    return null;
                }

                using WritableMediaBuffer output = allocator.Allocate(length);
                first.Memory.Span.CopyTo(output.Span);
                second.Memory.Span.CopyTo(output.Span[firstLength..]);
                return output.Publish();
            }
            finally
            {
                first?.Dispose();
                second?.Dispose();
            }

            MediaBuffer? EncodeRows(H264EncodingSliceRows rows, out int encodedLength)
            {
                using H264Picture slice = target.BorrowEncodingSlice(rows.Start / 16 * target.Sequence.WidthInMbs);
                return keyFrame
                    ? H264IntraEncoder.Encode(input, slice, quantizer, options.Quantizer, idrId, allocator,
                        maximumBytes, true, out encodedLength, token, options.Deblocking, rows)
                    : H264InterEncoder.Encode(input, slice, reference!, frameNumber, quantizer, allocator,
                        options, maximumBytes, true, out encodedLength, token, interpolation, rows);
            }
        }
    }
}
