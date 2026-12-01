// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Threading.Channels;
using Mediana.Codecs;
using Mediana.Core;
using Mediana.Core.Video;

namespace Mediana.Execution
{
    internal class IndependentVideoEncodeGroup(long index, int frameCapacity, Action<int> releaseFrames) : IDisposable
    {
        private const int PacketCapacity = 64;
        private readonly Channel<VideoFrame> frames = MediaEncodeChannel.Create<VideoFrame>(frameCapacity);
        private readonly Channel<MediaPacket> packets = MediaEncodeChannel.Create<MediaPacket>(PacketCapacity);
        private int encoderFrames;

        public ChannelWriter<VideoFrame> Input => frames.Writer;
        public ChannelReader<MediaPacket> Output => packets.Reader;
        public Task Worker { get; private set; } = Task.CompletedTask;

        public void Start(Func<IIndependentVideoEncoder> create, CancellationToken token)
        {
            Worker = Task.Run(() => RunAsync(create, token));
        }

        private async Task RunAsync(Func<IIndependentVideoEncoder> create, CancellationToken token)
        {
            Exception? error = await MediaEncodeChannel.ObserveAsync(EncodeAsync(create, token), token).ConfigureAwait(false);
            if (error is not null)
            {
                frames.Writer.TryComplete(error);
            }
            packets.Writer.TryComplete(error);
        }

        private async Task EncodeAsync(Func<IIndependentVideoEncoder> create, CancellationToken token)
        {
            try
            {
                using IIndependentVideoEncoder encoder = create();
                encoder.StartGroup(index);
                await using MediaEncodeSource<VideoFrame> source = new(ReadFrameAsync, encoder);
                while (await source.ReadPacketAsync(token).ConfigureAwait(false) is MediaPacket packet)
                {
                    bool written = false;
                    try
                    {
                        if (encoderFrames == 0)
                        {
                            throw new InvalidOperationException("The group encoder produced a packet without a frame.");
                        }
                        encoderFrames--;
                        releaseFrames(1);
                        await packets.Writer.WriteAsync(packet, token).ConfigureAwait(false);
                        written = true;
                    }
                    finally
                    {
                        if (!written)
                        {
                            packet.Dispose();
                        }
                    }
                }
                if (encoderFrames != 0)
                {
                    throw new InvalidOperationException("The group encoder completed before all frames produced packets.");
                }
            }
            finally
            {
                if (encoderFrames != 0)
                {
                    releaseFrames(encoderFrames);
                }
            }
        }

        private async ValueTask<VideoFrame?> ReadFrameAsync(CancellationToken token)
        {
            VideoFrame? frame = await MediaEncodeChannel.ReadAsync(frames.Reader, token).ConfigureAwait(false);
            if (frame is not null)
            {
                encoderFrames++;
            }
            return frame;
        }

        public void Dispose()
        {
            MediaResourceCleanup.DisposeAll(PendingResources());
        }

        private IEnumerable<IDisposable> PendingResources()
        {
            while (frames.Reader.TryRead(out VideoFrame? frame))
            {
                yield return frame;
                releaseFrames(1);
            }
            while (packets.Reader.TryRead(out MediaPacket? packet))
            {
                yield return packet;
            }
        }
    }
}
