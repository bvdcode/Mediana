// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Processing.Audio;

namespace Mediana
{
    internal class PreparedAudioTranscodeReader : IAsyncDisposable
    {
        private readonly PreparedAudioSource session;
        private readonly MediaBufferAllocator allocator;
        private readonly AudioResampler? resampler;
        private AudioFrame? opening;

        private PreparedAudioTranscodeReader(PreparedAudioSource session, MediaBufferAllocator allocator,
            AudioResampler? resampler)
        {
            this.session = session;
            this.allocator = allocator;
            this.resampler = resampler;
        }

        internal AudioFrame Opening => opening ?? throw new InvalidOperationException("The audio source has no opening frame.");
        internal long Samples { get; private set; }

        internal static async ValueTask<PreparedAudioTranscodeReader> OpenAsync(PreparedAudioSource session,
            int outputRate, MediaBufferAllocator allocator, CancellationToken cancellationToken)
        {
            AudioResampler? resampler = outputRate == session.Format.SampleRate
                ? null : new AudioResampler(session.ReadFrameAsync, outputRate, allocator);
            PreparedAudioTranscodeReader reader = new(session, allocator, resampler);
            try
            {
                reader.opening = await reader.ReadPreparedAsync(cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidDataException("The prepared audio contains no samples.");
                return reader;
            }
            catch
            {
                await reader.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        internal async ValueTask<AudioFrame?> ReadAsync(CancellationToken cancellationToken)
        {
            AudioFrame? frame = opening;
            opening = null;
            frame ??= await ReadPreparedAsync(cancellationToken).ConfigureAwait(false);
            if (frame is not null)
            {
                Samples = checked(Samples + frame.SamplesPerChannel);
            }
            return frame;
        }

        public async ValueTask DisposeAsync()
        {
            opening?.Dispose();
            opening = null;
            if (resampler is not null)
            {
                await resampler.DisposeAsync().ConfigureAwait(false);
            }
            GC.SuppressFinalize(this);
        }

        private async ValueTask<AudioFrame?> ReadPreparedAsync(CancellationToken cancellationToken)
        {
            if (resampler is null)
            {
                return await session.ReadFrameAsync(cancellationToken).ConfigureAwait(false);
            }
            using AudioFrame? resampled = await resampler.ReadFrameAsync(cancellationToken).ConfigureAwait(false);
            return resampled is null ? null : AudioSampleConverter.ConvertOrRetain(
                resampled, AudioSampleFormat.Float32, AudioStorageLayout.Interleaved, allocator, cancellationToken);
        }
    }
}
