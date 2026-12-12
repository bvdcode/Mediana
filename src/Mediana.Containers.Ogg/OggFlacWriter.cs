// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Ogg
{
    internal class OggFlacWriter(EncodedStreamInfo stream, FlacConfiguration configuration, OggPageWriter pages) : IContainerWriter
    {
        private readonly FlacPacketSequence sequence = new(stream.StreamIndex, configuration);
        private MediaPacket? pending;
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
                FlacFrameHeader frame = sequence.Validate(packet, out long end);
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
                        await pages.WritePacketAsync(pending.Data, sequence.Samples, false, false, cancellationToken).ConfigureAwait(false);
                        pending.Dispose();
                    }
                    pending = next;
                    next = null;
                    sequence.Advance(packet.PresentationTime, frame, end);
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
                sequence.ValidateComplete();
                MediaPacket last = pending ?? throw new InvalidOperationException("The last FLAC packet is missing.");
                bool written = false;
                try
                {
                    await pages.WritePacketAsync(last.Data, sequence.Samples, false, true, cancellationToken).ConfigureAwait(false);
                    last.Dispose();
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
