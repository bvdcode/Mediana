// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Execution;
using Mediana.Processing.Audio;

namespace Mediana
{
    internal class AudioTrackEncodingSource : IEncodedPacketSource
    {
        private readonly Func<CancellationToken, ValueTask<AudioFrame?>> read;
        private readonly AudioEncodingPcm converter;
        private readonly MediaBufferAllocator allocator;
        private readonly MediaEncodeSource<AudioFrame> source;
        private AudioFrame? opening;

        internal AudioTrackEncodingSource(Func<CancellationToken, ValueTask<AudioFrame?>> read,
            AudioEncodingPcm converter, MediaBufferAllocator allocator, IMediaEncoder<AudioFrame> encoder,
            AudioFrame opening)
        {
            ArgumentNullException.ThrowIfNull(read);
            ArgumentNullException.ThrowIfNull(converter);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentNullException.ThrowIfNull(encoder);
            ArgumentNullException.ThrowIfNull(opening);
            this.read = read;
            this.converter = converter;
            this.allocator = allocator;
            this.opening = opening;
            source = new(ReadPreparedAsync, encoder);
        }

        public EncodedStreamInfo Stream => source.Stream;
        internal long Frames { get; private set; }
        internal long Samples { get; private set; }

        public ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default) =>
            source.ReadPacketAsync(cancellationToken);

        public ValueTask DisposeAsync() => source.DisposeAsync();

        private async ValueTask<AudioFrame?> ReadPreparedAsync(CancellationToken cancellationToken)
        {
            AudioFrame? result;
            if (opening is not null)
            {
                result = opening;
                opening = null;
            }
            else
            {
                using AudioFrame? frame = await read(cancellationToken).ConfigureAwait(false);
                result = frame is null ? null : converter.Apply(frame, allocator, cancellationToken);
            }
            if (result is not null)
            {
                Frames = checked(Frames + 1);
                Samples = checked(Samples + result.SamplesPerChannel);
            }
            return result;
        }
    }
}
