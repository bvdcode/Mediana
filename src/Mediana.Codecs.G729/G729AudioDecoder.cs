// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.G729
{
    internal class G729AudioDecoder(int streamIndex, bool wordSerial, MediaBufferAllocator allocator)
        : AudioPacketDecoder(streamIndex, int.MaxValue)
    {
        private static readonly AudioFormat pcm = new(G729Speech.SampleRate, AudioSampleFormat.Signed16, AudioStorageLayout.Interleaved, "mono");
        private readonly G729PayloadDecoder codec = new();

        protected override AudioFrame Decode(MediaPacket packet, int maxSamples, CancellationToken cancellationToken)
        {
            int frameBytes = wordSerial ? G729Serial.BytesPerFrame : G729Speech.BytesPerFrame;
            int frames = packet.Data.Length / frameBytes;
            if (frames == 0 || packet.Data.Length % frameBytes != 0)
            {
                throw new InvalidDataException("The G.729 packet ends in an incomplete frame.");
            }

            int capacity = checked(frames * G729Speech.SamplesPerFrame);
            int samples = AudioPacketTiming.GetPresentationSamples(packet.Duration, G729Speech.SampleRate, capacity);
            if (samples != capacity)
            {
                throw new InvalidDataException("The G.729 packet duration does not match its frame count.");
            }
            using WritableMediaBuffer storage = allocator.Allocate(pcm.GetBufferSize(samples));
            Span<short> output = MemoryMarshal.Cast<byte, short>(storage.Span);
            if (wordSerial)
            {
                DecodeSerial(packet.Data.Span, output, cancellationToken);
            }
            else
            {
                codec.Decode(packet.Data.Span, output, cancellationToken);
            }
            using MediaBuffer decoded = storage.Publish();
            return new AudioFrame(pcm, samples, decoded, packet.PresentationTime);
        }

        protected override void ResetPredictors() => codec.Reset();

        private void DecodeSerial(ReadOnlySpan<byte> input, Span<short> output, CancellationToken token)
        {
            Span<byte> frame = stackalloc byte[G729Speech.BytesPerFrame];
            while (!input.IsEmpty)
            {
                token.ThrowIfCancellationRequested();
                if (!G729Serial.TryReadFrame(input, frame, out bool erased))
                {
                    throw new InvalidDataException("The G.729 word-serial frame is invalid.");
                }
                Span<short> block = output[..G729Speech.SamplesPerFrame];
                if (erased)
                {
                    codec.Conceal(1, block, token);
                }
                else
                {
                    codec.Decode(frame, block, token);
                }
                input = input[G729Serial.BytesPerFrame..];
                output = output[G729Speech.SamplesPerFrame..];
            }
        }
    }
}
