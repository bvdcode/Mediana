// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Pcm;
using Mediana.Containers;
using Mediana.Containers.Wave;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana.OperationComparison
{
    internal static class LosslessEncodingComparison
    {
        internal static async Task RunAsync(string input, string destination, IAudioEncoderFactory encoderFactory,
            IContainerWriterFactory writerFactory)
        {
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new WaveReaderFactory())
                .AddAudioDecoder(new PcmDecoderFactory()).AddAudioEncoder(encoderFactory)
                .AddContainerWriter(writerFactory).Build();
            MediaBufferAllocator allocator = new(64 * 1024 * 1024);
            MediaOperationProgress result;
            await using (RandomAccessStreamByteSource source = new(File.OpenRead(input)))
            await using (AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), streamIndex: null))
            {
                using AudioFrame first = await session.ReadFrameAsync() ?? throw new InvalidDataException("The WAVE contains no PCM frames.");
                using IMediaEncoder<AudioFrame> encoder = engine.CreateAudioEncoder(encoderFactory.CodecId, first.Format, new(1, first.Format.SampleRate), allocator);
                await using FileStream output = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                await using IContainerWriter writer = engine.CreateContainerWriter(writerFactory.FormatId, output, [encoder.Stream], allocator);
                bool opening = true;
                result = await MediaOperations.EncodeAudioAsync(ReadAsync, encoder, writer);

                ValueTask<AudioFrame?> ReadAsync(CancellationToken token)
                {
                    if (!opening) { return session.ReadFrameAsync(token); }
                    opening = false;
                    return ValueTask.FromResult<AudioFrame?>(first.Retain());
                }
            }
            if (allocator.AllocatedBytes != 0) { throw new InvalidDataException("Retained lossless encoding storage."); }
            await Console.Out.WriteLineAsync(FormattableString.Invariant($"packets={result.Packets}; retained_bytes=0"));
        }
    }
}
