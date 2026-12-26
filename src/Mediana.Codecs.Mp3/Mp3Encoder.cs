// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

using Mediana.Formats.Audio;

using Mediana.Formats;

namespace Mediana.Codecs.Mp3
{
    /// <summary>Encodes contiguous interleaved Float32 mono/stereo PCM into complete MPEG Layer III frames.
    /// Retains at most one input lease. Packets are independently owned; operations must not overlap.</summary>
    public partial class Mp3Encoder : IMediaEncoder<AudioFrame>, IAudioEncoderTiming
    {
        private readonly int frameSamples;
        private readonly AudioFormat format;
        private readonly Mp3FrameHeader header;
        private readonly MediaBufferAllocator allocator;
        private readonly Mp3EncoderOptions options;
        private Mp3EncoderWorkspace? workspace;
        private PcmEncoderInput input;
        private int buffered;
        private long packets;
        private long budgetRemainder;
        private bool completed;
        private bool drained;
        private bool disposed;
        private bool faulted;
        private int busy;

        private Mp3Encoder(AudioFormat format, Mp3FrameHeader header, EncodedStreamInfo stream,
            MediaBufferAllocator allocator, Mp3EncoderOptions options)
        {
            this.format = format;
            this.header = header;
            this.allocator = allocator;
            this.options = options;
            Stream = stream;
            frameSamples = header.SamplesPerFrame;
            input = new(format, stream.TimeBase);
        }

        public EncodedStreamInfo Stream { get; }
        public int PrimingSamples => Mp3AnalysisFilter.DelaySamples + Mp3HybridAnalysis.DelaySamples;
        public long InputSamplesPerChannel => input.AcceptedSamples;
        public int? PaddingSamples => drained ? (InputSamplesPerChannel == 0 ? 0 : checked((int)(packets * frameSamples - InputSamplesPerChannel - PrimingSamples))) : null;

        public static Mp3Encoder Create(AudioFormat format, TimeBase clock, MediaBufferAllocator allocator,
            Mp3EncoderOptions? options = null, int streamIndex = 0)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            clock.Validate();
            if (format.SampleFormat != AudioSampleFormat.Float32 || format.Layout != AudioStorageLayout.Interleaved ||
                !(format.Channels.SequenceEqual(["front-center"]) || format.Channels.SequenceEqual(["mono"]) ||
                    format.Channels.SequenceEqual(["front-left", "front-right"])))
            {
                throw new NotSupportedException("MP3 encoding requires interleaved Float32 mono or stereo PCM.");
            }
            if (clock.Numerator != 1 || clock.Denominator % format.SampleRate != 0)
            {
                throw new NotSupportedException("The MP3 output clock must represent every input sample exactly.");
            }
            options ??= new();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumInputSamplesPerChannel);
            Mp3FrameHeader header = Mp3FrameHeader.Create(format.SampleRate, format.Channels.Count, options.BitRate);
            byte[] configuration = new byte[4];
            header.Write(configuration);
            EncodedStreamInfo stream = new(streamIndex, MediaKind.Audio, Mp3FrameHeader.CodecId, StreamFormats.Mp3, clock, configuration);
            return new(format, header, stream, allocator, options);
        }

        public CodecInputStatus TrySend(AudioFrame frame, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable();
                ArgumentNullException.ThrowIfNull(frame);
                cancellationToken.ThrowIfCancellationRequested();
                if (completed)
                {
                    throw new InvalidOperationException("MP3 encoding input is complete.");
                }
                if (input.HasPending || buffered == frameSamples)
                {
                    return CodecInputStatus.OutputRequired;
                }
                if (!input.MatchesFormat(frame.Format) ||
                    frame.SamplesPerChannel > options.MaximumInputSamplesPerChannel || frame.Timestamp is not MediaTimestamp timestamp)
                {
                    throw new NotSupportedException("MP3 input must keep its configured PCM format, known timestamp and input sample budget.");
                }
                input.Accept(frame, timestamp, "MP3 input timestamps must be sample-exact and contiguous.");
                return CodecInputStatus.Accepted;
            }
            catch (Exception error)
            {
                Fault(error);
                throw;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public CodecOutput<MediaPacket> Receive(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable();
                cancellationToken.ThrowIfCancellationRequested();
                return ReceiveCore(cancellationToken);
            }
            catch (Exception error)
            {
                Fault(error);
                throw;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public void CompleteInput()
        {
            Enter();
            try
            {
                EnsureUsable();
                completed = true;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public void Reset()
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                faulted = true;
                input.Release(ref workspace);
                completed = drained = faulted = false;
                input.ResetTiming();
                packets = 0;
                budgetRemainder = 0;
                buffered = 0;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private void Fault(Exception error)
        {
            faulted = true;
            input.Release(ref workspace, error);
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("The MP3 encoder has failed and requires reset or disposal.");
            }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent MP3 encoder operations are not supported.");
            }
        }

        public void Dispose()
        {
            Enter();
            try
            {
                disposed = true;
                input.Release(ref workspace);
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
            GC.SuppressFinalize(this);
        }
    }
}
