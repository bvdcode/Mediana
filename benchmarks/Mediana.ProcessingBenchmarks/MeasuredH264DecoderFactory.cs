// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.ProcessingBenchmarks
{
    internal class MeasuredH264DecoderFactory : H264DecoderFactory, IVideoDecoderFactory
    {
        private int created;
        public int Created => Volatile.Read(ref created);

        IMediaCodec<MediaPacket, VideoFrame> IDecoderFactory<VideoFrame>.Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            IMediaCodec<MediaPacket, VideoFrame> decoder = Create(stream, allocator);
            Interlocked.Increment(ref created);
            return decoder;
        }
    }
}
