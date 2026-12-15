// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Mp3
{
    internal class Mp3Decoder : IMediaCodec<MediaPacket, AudioFrame>, IPacketPrerollDecoder
    {
        private readonly int streamIndex;
        private readonly Mp3FrameHeader configuration;
        private readonly MediaBufferAllocator allocator;
        private readonly int maxFrameBytes;
        private readonly AudioFormat format;
        private readonly int synthesisWarmupPackets;
        private Mp3DecoderWorkspace? workspace;
        private AudioFrame? pending;
        private readonly Mp3FrameInfo frameInfo = new();
        private long prerollRemaining;
        private bool startsAtStreamBeginning = true;
        private bool completed;
        private bool disposed;
        private bool faulted;

        public Mp3Decoder(int streamIndex, Mp3FrameHeader configuration, MediaBufferAllocator allocator, int maxFrameBytes)
        {
            this.streamIndex = streamIndex;
            this.configuration = configuration;
            this.allocator = allocator;
            this.maxFrameBytes = maxFrameBytes;
            string[] channels = configuration.ChannelCount switch
            {
                1 => ["front-center"],
                2 => ["front-left", "front-right"],
                _ => throw new NotSupportedException("The MP3 channel layout is not supported.")
            };
            format = new AudioFormat(configuration.SampleRate, AudioSampleFormat.Float32, AudioStorageLayout.Interleaved, channels);
            (int warmupPackets, int minimumBitRate) = configuration.Version switch
            {
                MpegAudioVersion.Mpeg1 => (1, 32000),
                MpegAudioVersion.Mpeg2 or MpegAudioVersion.Mpeg25 => (2, 8000),
                _ => throw new ArgumentOutOfRangeException(nameof(configuration))
            };
            synthesisWarmupPackets = warmupPackets;
            Mp3FrameHeader minimumFrame = Mp3FrameHeader.Create(configuration.SampleRate, configuration.ChannelCount, minimumBitRate);
            int minimumSlots = minimumFrame.FrameBytes - Mp3FrameHeader.HeaderBytes - minimumFrame.SideInfoBytes - sizeof(ushort);
            int maximumReservoir = Mp3BitReservoir.GetMaximumBackBytes(configuration.Version);
            RequiredPrerollPackets = (maximumReservoir + minimumSlots - 1) / minimumSlots + synthesisWarmupPackets;
        }

        public int RequiredPrerollPackets { get; }

        public CodecInputStatus TrySend(MediaPacket input, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(input);
            EnsureUsable();
            bool succeeded = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (completed)
                {
                    throw new InvalidOperationException("MP3 input is complete.");
                }
                if (pending is not null)
                {
                    succeeded = true;
                    return CodecInputStatus.OutputRequired;
                }
                if (input.StreamIndex != streamIndex || input.Data.IsEmpty)
                {
                    throw new InvalidDataException("The MP3 packet is empty or belongs to a different stream.");
                }
                if (input.Data.Length > maxFrameBytes)
                {
                    throw new NotSupportedException("The MP3 packet exceeds the configured frame limit.");
                }
                ReadOnlySpan<byte> packet = input.Data.Span;
                Mp3FrameHeader header = frameInfo.Read(packet);
                if (header.Version != configuration.Version || header.SampleRate != configuration.SampleRate
                    || header.ChannelCount != configuration.ChannelCount || header.Emphasis != 0)
                {
                    throw new NotSupportedException("MP3 format changes or de-emphasis are not supported.");
                }
                workspace ??= new Mp3DecoderWorkspace(allocator, configuration, maxFrameBytes, startsAtStreamBeginning);
                int offset = Mp3FrameHeader.HeaderBytes + (header.HasCrc ? sizeof(ushort) : 0) + header.SideInfoBytes;
                ReadOnlySpan<byte> slots = packet[offset..];
                int padding = GetPadding(input, header.SamplesPerFrame);
                if (prerollRemaining > synthesisWarmupPackets)
                {
                    workspace.Reservoir.Prime(slots, frameInfo.MainDataBegin, frameInfo.MainDataBits, cancellationToken);
                }
                else
                {
                    using WritableMediaBuffer writable = allocator.Allocate(format.GetBufferSize(header.SamplesPerFrame));
                    ReadOnlySpan<byte> data = workspace.Reservoir.Assemble(slots, frameInfo.MainDataBegin, frameInfo.MainDataBits, cancellationToken);
                    Span<float> output = MemoryMarshal.Cast<byte, float>(writable.Span);
                    Mp3FrameDecoder.Decode(data, header, frameInfo, workspace, output, cancellationToken);
                    if (prerollRemaining == 0)
                    {
                        pending = CreateFrame(input, writable, header, padding);
                    }
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (prerollRemaining > 0)
                {
                    prerollRemaining--;
                }
                succeeded = true;
                return CodecInputStatus.Accepted;
            }
            finally
            {
                if (!succeeded)
                {
                    Fault();
                }
            }
        }

        private static int GetPadding(MediaPacket input, int samples)
        {
            int padding = input.TryGetSideData(AudioPacketPadding.Kind, out MediaPacketSideDataView sideData)
                ? AudioPacketPadding.Read(sideData).Samples : 0;
            if (padding < -samples || padding > samples)
            {
                throw new InvalidDataException("MP3 packet padding exceeds its decoded sample count.");
            }
            return padding;
        }

        private AudioFrame? CreateFrame(MediaPacket input, WritableMediaBuffer writable, Mp3FrameHeader header, int padding)
        {
            int count = header.SamplesPerFrame - Math.Abs(padding);
            if (count == 0)
            {
                return null;
            }
            using MediaBuffer buffer = writable.Publish();
            if (padding == 0)
            {
                return new AudioFrame(format, count, buffer, input.PresentationTime);
            }
            int start = Math.Max(0, -padding);
            MediaTimestamp? timestamp = input.PresentationTime;
            if (start != 0 && timestamp is MediaTimestamp known)
            {
                MediaTimestamp origin = known.AlignToTickRate(header.SampleRate);
                int ticksPerSample = origin.TimeBase.Denominator / header.SampleRate;
                timestamp = new(checked(origin.Value + (long)start * ticksPerSample), origin.TimeBase);
            }
            using MediaBuffer selected = buffer.Slice(start * format.Channels.Count * sizeof(float), format.GetBufferSize(count));
            return new AudioFrame(format, count, selected, timestamp);
        }

        public CodecOutput<AudioFrame> Receive(CancellationToken cancellationToken = default)
        {
            EnsureUsable();
            if (cancellationToken.IsCancellationRequested)
            {
                Fault();
                cancellationToken.ThrowIfCancellationRequested();
            }
            if (pending is not null)
            {
                AudioFrame frame = pending;
                pending = null;
                return CodecOutput<AudioFrame>.Available(frame);
            }
            return completed ? CodecOutput<AudioFrame>.EndOfStream : CodecOutput<AudioFrame>.InputRequired;
        }

        public void CompleteInput()
        {
            EnsureUsable();
            if (prerollRemaining != 0)
            {
                Fault();
                throw new InvalidDataException("The MP3 stream ends before completing seek preroll.");
            }
            completed = true;
            workspace?.Dispose();
            workspace = null;
        }

        public void Reset()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            pending?.Dispose();
            pending = null;
            workspace?.Dispose();
            workspace = null;
            completed = false;
            faulted = false;
            prerollRemaining = 0;
            startsAtStreamBeginning = true;
        }

        public void ResetForPreroll(long packetCount, bool startsAtStreamBeginning)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(packetCount);
            if (!startsAtStreamBeginning)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(packetCount, RequiredPrerollPackets);
            }
            Reset();
            this.startsAtStreamBeginning = startsAtStreamBeginning;
            prerollRemaining = packetCount;
        }

        private void Fault()
        {
            Reset();
            faulted = true;
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("The MP3 decoder has failed and requires reset or disposal.");
            }
        }

        public void Dispose()
        {
            if (!disposed)
            {
                Reset();
                disposed = true;
            }
            GC.SuppressFinalize(this);
        }
    }
}
