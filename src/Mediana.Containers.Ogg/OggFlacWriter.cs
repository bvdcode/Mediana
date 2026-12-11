// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Ogg
{
    internal class OggFlacWriter(EncodedStreamInfo stream, FlacConfiguration configuration, OggPageWriter pages) : IContainerWriter
    {
        private readonly TimeBase sampleClock = new(1, configuration.SampleRate);
        private MediaPacket? pending;
        private MediaTimestamp? origin;
        private long samples;
        private long frames;
        private bool? variableBlocks;
        private bool shortFixedBlock;
        private bool completed;
        private bool disposed;
        private bool faulted;
        private int busy;

        public async ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureOpen();
                ArgumentNullException.ThrowIfNull(packet);
                cancellationToken.ThrowIfCancellationRequested();
                FlacFrameHeader frame = Validate(packet);
                long end = checked(samples + frame.BlockSize);
                MediaPacket? next = packet.Retain();
                bool written = false;
                try
                {
                    if (pending is null)
                    {
                        await WriteHeadersAsync(cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await pages.WritePacketAsync(pending.Data, samples, false, false, cancellationToken).ConfigureAwait(false);
                        pending.Dispose();
                    }
                    pending = next;
                    next = null;
                    origin ??= packet.PresentationTime;
                    variableBlocks ??= frame.VariableBlockSize;
                    shortFixedBlock = !frame.VariableBlockSize && frame.BlockSize < configuration.MaximumBlockSize;
                    samples = end;
                    frames++;
                    written = true;
                }
                finally
                {
                    next?.Dispose();
                    if (!written) { Fault(); }
                }
            }
            finally { Exit(); }
        }

        private FlacFrameHeader Validate(MediaPacket packet)
        {
            if (packet.StreamIndex != stream.StreamIndex || packet.PresentationTime is not MediaTimestamp time ||
                packet.DecodeTime is MediaTimestamp decode && decode != time || packet.Duration is not MediaDuration duration)
            {
                throw new InvalidDataException("An Ogg FLAC packet requires its stream index, presentation time and duration.");
            }
            MediaTimestamp start = origin ?? time;
            TimeBase common = TimeBase.Common(sampleClock, start.TimeBase, time.TimeBase);
            long relative = checked(time.Rescale(common, TimestampRounding.TowardZero).Value - start.Rescale(common, TimestampRounding.TowardZero).Value);
            if (new MediaTimestamp(relative, common) != new MediaTimestamp(samples, sampleClock) ||
                !FlacFrameHeader.TryRead(packet.Data.Span, configuration, out FlacFrameHeader frame) ||
                packet.Data.Length - frame.ByteLength < 3 ||
                new MediaTimestamp(duration.Value, duration.TimeBase) != new MediaTimestamp(frame.BlockSize, sampleClock))
            {
                throw new InvalidDataException("Ogg FLAC packets must contain a complete frame on a contiguous sample clock.");
            }
            if (frame.Number != (frame.VariableBlockSize ? samples : frames) || shortFixedBlock ||
                variableBlocks is bool variable && variable != frame.VariableBlockSize)
            {
                throw new InvalidDataException("The Ogg FLAC frame numbering or blocking strategy is inconsistent.");
            }
            return frame;
        }

        private async ValueTask WriteHeadersAsync(CancellationToken token)
        {
            byte[] identification = new byte[17 + FlacConfiguration.StreamInfoBytes];
            identification[0] = 0x7f;
            "FLAC"u8.CopyTo(identification.AsSpan(1));
            identification[5] = 1;
            identification[8] = 1;
            "fLaC"u8.CopyTo(identification.AsSpan(9));
            identification[16] = FlacConfiguration.StreamInfoBytes;
            stream.Configuration.Span.CopyTo(identification.AsSpan(17));
            await pages.WritePacketAsync(identification, 0, true, false, token).ConfigureAwait(false);
            byte[] comment = [0x84, 0, 0, 15, 7, 0, 0, 0, .. "Mediana"u8, 0, 0, 0, 0];
            await pages.WritePacketAsync(comment, 0, false, false, token).ConfigureAwait(false);
        }

        public async ValueTask CompleteAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureOpen();
                cancellationToken.ThrowIfCancellationRequested();
                if (pending is null || (configuration.TotalSamples != 0 && configuration.TotalSamples != samples))
                {
                    throw new InvalidDataException("The Ogg FLAC sample count differs from the stream declaration or is empty.");
                }
                bool written = false;
                try
                {
                    await pages.WritePacketAsync(pending.Data, samples, false, true, cancellationToken).ConfigureAwait(false);
                    pending.Dispose();
                    pending = null;
                    completed = true;
                    written = true;
                }
                finally
                {
                    if (!written) { Fault(); }
                }
            }
            finally { Exit(); }
        }

        private void Fault()
        {
            faulted = true;
            ReleaseStorage();
        }

        private void ReleaseStorage()
        {
            try { pending?.Dispose(); }
            finally
            {
                pending = null;
                pages.Dispose();
            }
        }

        private void EnsureOpen()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed || faulted) { throw new InvalidOperationException("The Ogg writer is finished or failed."); }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                ReleaseStorage();
                return ValueTask.CompletedTask;
            }
            finally { Exit(); }
        }

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("Concurrent Ogg writer operations are not supported.");
            }
        }

        private void Exit() => Volatile.Write(ref busy, 0);
    }
}
