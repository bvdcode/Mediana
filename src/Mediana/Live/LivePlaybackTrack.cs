// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Execution;

namespace Mediana
{
    internal class LivePlaybackTrack<T>(ILivePacketInput input, EncodedStreamInfo stream, IMediaCodec<MediaPacket, T> decoder,
        TimeSpan audioBufferDuration) : IDisposable where T : class, IDisposable
    {
        private readonly MediaDecodePipeline<T> pipeline = new(input, decoder, stream.StreamIndex);
        private readonly long audioWindowTicks = audioBufferDuration.Ticks;

        public EncodedStreamInfo Stream { get; } = stream;
        public ILivePacketInput Input { get; } = input;
        public LivePacketQueue? Queue => Input as LivePacketQueue;

        public async Task DecodeAsync(LiveFrameQueue<T> output, MediaReadBudget budget, CancellationToken token)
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
                    output.Publish(frame, audio.SamplesPerChannel, rate, capacity);
                }
                else
                {
                    output.Publish(frame, 1, 1, 1);
                }
            }
        }

        public void Dispose()
        {
            MediaResourceCleanup.DisposeAll([pipeline, Input]);
            GC.SuppressFinalize(this);
        }
    }
}
