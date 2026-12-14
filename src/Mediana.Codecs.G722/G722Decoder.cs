// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.G722
{
    internal class G722Decoder(int streamIndex, G722Configuration configuration, MediaBufferAllocator allocator)
        : AudioPacketDecoder(streamIndex, int.MaxValue)
    {
        private readonly G722PayloadDecoder decoder = new(configuration);
        private readonly AudioFormat format = new(configuration.SampleRate, AudioSampleFormat.Signed16, AudioStorageLayout.Interleaved, "mono");

        protected override AudioFrame Decode(MediaPacket packet, int maxSamples, CancellationToken cancellationToken)
        {
            int capacity = configuration.GetSampleCapacity(packet.Data.Length);
            int samples = AudioPacketTiming.GetPresentationSamples(packet.Duration, format.SampleRate, capacity);
            if (samples == 0 || configuration.GetPayloadSize(samples) != packet.Data.Length)
            {
                throw new InvalidDataException("The G.722 packet duration does not match its coded samples.");
            }

            using WritableMediaBuffer storage = allocator.Allocate(format.GetBufferSize(samples));
            decoder.Decode(packet.Data.Span, MemoryMarshal.Cast<byte, short>(storage.Span), samples, cancellationToken);
            using MediaBuffer data = storage.Publish();
            return new AudioFrame(format, samples, data, packet.PresentationTime);
        }

        protected override void ResetPredictors() => decoder.Reset();
    }
}
