// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;
using Mediana.Codecs.Aac;
using Mediana.Codecs.Ac3;
using Mediana.Codecs.Alac;
using Mediana.Codecs.Dts;
using Mediana.Codecs.Flac;
using Mediana.Codecs.Mp3;
using Mediana.Codecs.Opus;
using Mediana.Codecs.Vorbis;
using Mediana.Containers.Ac3;
using Mediana.Containers.Flac;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Containers.Mp3;
using Mediana.Containers.Ogg;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.OperationComparison
{
    internal static class AudioComparison
    {
        public static async Task RunAsync(string input, string destination, AudioSampleFormat? pcmFormat = null, int? streamIndex = null,
            OggReadOptions? oggOptions = null)
        {
            using Process process = Process.GetCurrentProcess();
            long allocated = GC.GetTotalAllocatedBytes(true);
            TimeSpan cpu = process.TotalProcessorTime;
            Stopwatch watch = Stopwatch.StartNew();
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory())
                .AddContainer(new MatroskaReaderFactory()).AddContainer(new OggReaderFactory(oggOptions))
                .AddContainer(new Mp3ReaderFactory()).AddContainer(new Ac3ReaderFactory()).AddContainer(new FlacReaderFactory())
                .AddAudioDecoder(new AacDecoderFactory())
                .AddAudioDecoder(new AlacDecoderFactory()).AddAudioDecoder(new DtsDecoderFactory()).AddAudioDecoder(new FlacDecoderFactory())
                .AddAudioDecoder(new Ac3DecoderFactory(applyDynamicRangeCompression: false))
                .AddAudioDecoder(new Eac3DecoderFactory(applyDynamicRangeCompression: false))
                .AddAudioDecoder(new Mp3DecoderFactory()).AddAudioDecoder(new OpusDecoderFactory())
                .AddAudioDecoder(new VorbisDecoderFactory()).Build();
            MediaBufferAllocator allocator = new(long.MaxValue, MemoryPool<byte>.Shared);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(input));
            await using AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), streamIndex);
            long samples = pcmFormat is AudioSampleFormat format
                ? await WritePcmAsync(session, destination, allocator, format)
                : await WriteDigestAsync(session, destination);
            await session.DisposeAsync();
            if (samples == 0 || allocator.AllocatedBytes != 0)
            {
                throw new InvalidDataException("Empty audio output or retained decoder storage.");
            }
            watch.Stop();
            cpu = process.TotalProcessorTime - cpu;
            allocated = GC.GetTotalAllocatedBytes(true) - allocated;
            process.Refresh();
            await Console.Out.WriteLineAsync(FormattableString.Invariant($"samples={samples}; eof=true; retained_bytes=0; elapsed-ms={watch.Elapsed.TotalMilliseconds:F3}; cpu-ms={cpu.TotalMilliseconds:F3}; allocated-bytes={allocated}; peak-rss-bytes={process.PeakWorkingSet64}"));
        }

        private static async Task<long> WritePcmAsync(AudioSession session, string destination, MediaBufferAllocator allocator,
            AudioSampleFormat format)
        {
            await using FileStream output = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            PcmStreamWriteResult result = await PcmStreamWriter.WriteFramesAsync(session.ReadFrameAsync, output, allocator, PcmByteOrder.LittleEndian);
            if (result.Format?.SampleFormat != format)
            {
                throw new InvalidDataException($"The audio corpus operation requires native interleaved {format} PCM.");
            }
            return result.SamplesPerChannel;
        }

        private static async Task<long> WriteDigestAsync(AudioSession session, string destination)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long samples = 0, bytes = 0;
            int frames = 0;
            while (await session.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    ReadOnlySpan<byte> pcm = frame.GetPlane(0).Span;
                    hash.AppendData(pcm);
                    samples += frame.SamplesPerChannel;
                    bytes += pcm.Length;
                    frames++;
                }
            }
            string digest = Convert.ToHexStringLower(hash.GetHashAndReset());
            await using FileStream output = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            await using StreamWriter writer = new(output);
            await writer.WriteLineAsync(FormattableString.Invariant($"frames={frames}; samples={samples}; bytes={bytes}; sha256={digest}"));
            return samples;
        }
    }
}
