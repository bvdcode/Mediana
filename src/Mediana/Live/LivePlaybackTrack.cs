// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Execution;

namespace Mediana
{
    internal class LivePlaybackTrack<T> : IDisposable where T : class, IDisposable
    {
        private readonly MediaDecodePipeline<T> pipeline;
        private readonly long audioWindowTicks;

        public LivePlaybackTrack(ContainerInfo info, EncodedStreamInfo stream, IMediaCodec<MediaPacket, T> decoder,
            IRandomAccessInspector? inspector, LivePlaybackOptions options)
        {
            Stream = stream;
            audioWindowTicks = options.AudioBufferDuration.Ticks;
            Input = new(info, stream, decoder is IIntraFrameVideoDecoder, inspector, decoder.Reset, options);
            pipeline = new(Input, decoder, stream.StreamIndex);
        }

        public EncodedStreamInfo Stream { get; }
        public LivePacketReader Input { get; }
        public LiveFrameQueue<T> Output { get; } = new();

        public async Task DecodeAsync(MediaReadBudget budget, CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                budget.CountFrameRead();
                T? frame = await pipeline.ReadAsync(token).ConfigureAwait(false);
                if (frame is null) { return; }
                if (frame is AudioFrame audio)
                {
                    int rate = audio.Format.SampleRate;
                    Int128 capacity = (Int128)rate * audioWindowTicks / TimeSpan.TicksPerSecond;
                    Output.Publish(frame, audio.SamplesPerChannel, rate, capacity);
                }
                else
                {
                    Output.Publish(frame, 1, 1, 1);
                }
            }
        }

        public void Dispose()
        {
            MediaResourceCleanup.DisposeAll([pipeline, Input, Output]);
            GC.SuppressFinalize(this);
        }
    }
}
