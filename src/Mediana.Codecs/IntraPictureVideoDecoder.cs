// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Video;

namespace Mediana.Codecs
{
    internal class IntraPictureVideoDecoder(int streamIndex, Func<MediaPacket, CancellationToken, VideoFrame> decode)
        : IMediaCodec<MediaPacket, VideoFrame>
    {
        private VideoFrame? output;
        private bool completed;
        private bool faulted;
        private bool disposed;
        private int busy;

        public CodecInputStatus TrySend(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            if (packet.StreamIndex != streamIndex)
            {
                throw new ArgumentException("The packet belongs to a different stream.", nameof(packet));
            }
            Enter();
            try
            {
                EnsureUsable();
                cancellationToken.ThrowIfCancellationRequested();
                if (completed)
                {
                    throw new InvalidOperationException("Decoder input is complete.");
                }
                if (output is not null)
                {
                    return CodecInputStatus.OutputRequired;
                }

                bool decoded = false;
                try
                {
                    output = decode(packet, cancellationToken);
                    decoded = true;
                    return CodecInputStatus.Accepted;
                }
                finally
                {
                    faulted = !decoded;
                }
            }
            finally
            {
                Exit();
            }
        }

        public CodecOutput<VideoFrame> Receive(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable();
                cancellationToken.ThrowIfCancellationRequested();
                if (output is not VideoFrame frame)
                {
                    return completed ? CodecOutput<VideoFrame>.EndOfStream : CodecOutput<VideoFrame>.InputRequired;
                }
                output = null;
                return CodecOutput<VideoFrame>.Available(frame);
            }
            finally
            {
                Exit();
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
                Exit();
            }
        }

        public void Reset()
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                Release();
                completed = faulted = false;
            }
            finally
            {
                Exit();
            }
        }

        public void Dispose()
        {
            Enter();
            try
            {
                disposed = true;
                Release();
            }
            finally
            {
                Exit();
            }
        }

        private void Release()
        {
            output?.Dispose();
            output = null;
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("The decoder requires a reset after failure.");
            }
        }

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("Concurrent decoder operations are not supported.");
            }
        }

        private void Exit() => Volatile.Write(ref busy, 0);
    }
}
