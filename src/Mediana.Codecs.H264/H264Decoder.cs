// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal partial class H264Decoder(int streamIndex, H264Configuration initialConfiguration,
        MediaBufferAllocator allocator, H264DecoderOptions options, VideoColorDescription? colorDescription = null,
        VideoAspectRatioDescription? aspectRatioDescription = null, Action<string>? warningHandler = null)
        : IMediaCodec<MediaPacket, VideoFrame>, IVideoPresentationPrerollDecoder, IIndexedVideoOpeningDecoder, ILiveVideoRestart
    {
        private readonly H264Configuration startupConfiguration = initialConfiguration;
        private H264Configuration configuration = initialConfiguration;
        private H264ReferenceBuffer references = new();
        private H264AuxiliaryDecoder? auxiliary;
        private H264ColourPlaneDecoder? colourDecoder;
        private H264FrameQueue frames = new(allocator);
        private H264PictureOrderState order = new();
        private MediaTimestamp? presentationStart;
        private H264SequenceParameterSet? checkedBufferLevel;
        private bool reportedBufferLevel;
        private bool reportedSpsPadding;
        private bool reportedPpsPadding;
        private bool reportedCabacPadding;
        private bool reportedPictureTiming;
        private bool inputCompleted;
        private bool endStream;
        private bool faulted;
        private bool disposed;
        private int busy;

        public bool HasOneFramePerPacket { get; init; }

        int IIndexedVideoOpeningDecoder.OpeningLookaheadPackets => frames.HasReady ? 0 : frames.OpeningLookaheadPackets;

        void IIndexedVideoOpeningDecoder.ReleaseOpeningFrame() => frames.ReleaseOpeningFrame();

        public void SetPresentationStart(MediaTimestamp start)
        {
            start.TimeBase.Validate();
            Enter();
            try
            {
                EnsureAvailable();
                presentationStart = start;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public CodecInputStatus TrySend(MediaPacket input, CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                EnsureAvailable();
                ArgumentNullException.ThrowIfNull(input);
                cancellationToken.ThrowIfCancellationRequested();
                if (inputCompleted)
                {
                    throw new InvalidOperationException("H.264 input has already been completed.");
                }
                if (frames.HasReady)
                {
                    succeeded = true;
                    return CodecInputStatus.OutputRequired;
                }
                if (input.StreamIndex != streamIndex)
                {
                    throw new ArgumentException("The packet belongs to another stream.", nameof(input));
                }
                if (endStream)
                {
                    throw new InvalidDataException("The H.264 stream has already ended.");
                }
                H264AccessUnit unit = H264AccessUnitReader.Read(input.Data, configuration, options, cancellationToken);
                if (unit.Slices.Count != 0)
                {
                    DecodePicture(unit, input, cancellationToken);
                }
                if (unit.EndSequence)
                {
                    EndSequence();
                }
                cancellationToken.ThrowIfCancellationRequested();
                configuration = unit.Configuration;
                endStream = unit.EndStream;
                succeeded = true;
                return CodecInputStatus.Accepted;
            }
            finally
            {
                Finish(succeeded);
            }
        }

        public CodecOutput<VideoFrame> Receive(CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                EnsureAvailable();
                cancellationToken.ThrowIfCancellationRequested();
                VideoFrame? frame = frames.Receive();
                CodecOutput<VideoFrame> output = frame is not null ? CodecOutput<VideoFrame>.Available(frame)
                    : inputCompleted ? CodecOutput<VideoFrame>.EndOfStream : CodecOutput<VideoFrame>.InputRequired;
                succeeded = true;
                return output;
            }
            finally
            {
                Finish(succeeded);
            }
        }

        public void CompleteInput()
        {
            Enter();
            bool succeeded = false;
            try
            {
                EnsureAvailable();
                CompleteDecodedInput();
                inputCompleted = true;
                succeeded = true;
            }
            finally
            {
                Finish(succeeded);
            }
        }

        public bool PrepareRestart(MediaPacket packet, CancellationToken cancellationToken)
        {
            Enter();
            try
            {
                EnsureAvailable();
                if (packet.StreamIndex != streamIndex)
                {
                    throw new ArgumentException("The packet belongs to another stream.", nameof(packet));
                }
                H264AccessUnit unit = H264AccessUnitReader.Read(packet.Data, configuration, options, cancellationToken);
                if (unit.Slices.Count != 0 && H264Nal.Type(unit.Slices[0].Span) == 5) { return true; }
                configuration = unit.Configuration;
                return false;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public void Reset() => Reset(true);
        public void ResetPictures() => Reset(false);

        private void Reset(bool resetConfiguration)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                ResetDecodedState();
                if (resetConfiguration) { configuration = startupConfiguration; }
                presentationStart = null;
                inputCompleted = false;
                endStream = false;
                faulted = false;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public void Dispose()
        {
            Enter();
            try
            {
                if (!disposed)
                {
                    disposed = true;
                    DisposeDecodedState();
                }
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private void EndSequence()
        {
            frames.Drain();
            ReleaseDecodedState();
            references = new H264ReferenceBuffer();
            order = new H264PictureOrderState();
        }

        private void CompleteDecodedInput()
        {
            frames.Drain();
            ReleaseDecodedState();
        }

        private void ResetDecodedState()
        {
            frames.Dispose();
            ReleaseDecodedState();
            frames = new H264FrameQueue(allocator);
            references = new H264ReferenceBuffer();
            order = new H264PictureOrderState();
        }

        private void DisposeDecodedState()
        {
            frames.Dispose();
            ReleaseDecodedState();
        }

        private void ReleaseDecodedState()
        {
            references.Dispose();
            ReleaseAdditionalPlanes();
        }

        private void EnsureAvailable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("H.264 decoding has failed; reset or dispose the decoder.");
            }
        }

        private void Finish(bool succeeded)
        {
            try
            {
                if (!succeeded)
                {
                    faulted = true;
                    DisposeDecodedState();
                }
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent decoder operations are not supported.");
            }
        }
    }
}
