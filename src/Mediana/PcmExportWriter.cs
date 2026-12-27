// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.IO;
using Mediana.Processing.Audio;

namespace Mediana
{
    internal class PcmExportWriter
    {
        private readonly Func<CancellationToken, ValueTask<AudioFrame?>> read;
        private readonly AudioFramePreparation preparation;
        private readonly IAudioFrameWriter writer;
        private readonly MediaBufferAllocator allocator;
        private readonly CountingWriteStream output;
        private readonly AudioFormat format;
        private readonly MediaDuration? total;
        private readonly Action<MediaOutputProgress>? progress;
        private long samples;

        internal PcmExportWriter(Func<CancellationToken, ValueTask<AudioFrame?>> read, AudioFramePreparation preparation,
            IAudioFrameWriter writer, MediaBufferAllocator allocator, CountingWriteStream output, AudioFormat format,
            MediaDuration? total, Action<MediaOutputProgress>? progress)
        {
            this.read = read;
            this.preparation = preparation;
            this.writer = writer;
            this.allocator = allocator;
            this.output = output;
            this.format = format;
            this.total = total;
            this.progress = progress;
        }

        internal async Task<PcmExportResult> WriteAsync(AudioFrame first, CancellationToken cancellationToken)
        {
            using (first)
            {
                await WriteFrameAsync(first, cancellationToken).ConfigureAwait(false);
            }
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using AudioFrame? frame = await read(cancellationToken).ConfigureAwait(false);
                if (frame is null)
                {
                    break;
                }
                await WriteFrameAsync(frame, cancellationToken).ConfigureAwait(false);
            }
            await writer.CompleteAsync(cancellationToken).ConfigureAwait(false);
            progress?.Invoke(new(new(samples, new TimeBase(1, format.SampleRate)), output.BytesWritten, true, total));
            return new(samples, format, output.BytesWritten);
        }

        private async ValueTask WriteFrameAsync(AudioFrame frame, CancellationToken cancellationToken)
        {
            using AudioFrame pcm = preparation.PrepareOrRetain(frame, allocator, cancellationToken);
            await writer.WriteFrameAsync(pcm, cancellationToken).ConfigureAwait(false);
            samples = checked(samples + pcm.SamplesPerChannel);
            progress?.Invoke(new(new(samples, new TimeBase(1, format.SampleRate)), output.BytesWritten, false, total));
        }
    }
}
