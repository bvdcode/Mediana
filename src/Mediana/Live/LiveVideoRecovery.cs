// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core;

namespace Mediana
{
    internal record LiveVideoRecovery(Action Reset, Func<MediaPacket, CancellationToken, bool> Prepare, bool AwaitStart)
    {
        public static LiveVideoRecovery? Create<T>(EncodedStreamInfo stream, IDecoderFactory<T> factory,
            IMediaCodec<MediaPacket, T> decoder, bool dropLate, bool awaitStart) where T : class, IDisposable
        {
            if (stream.Kind != MediaKind.Video || decoder is IIntraFrameVideoDecoder || !(dropLate || awaitStart))
            {
                return null;
            }
            if (stream.Format.Boundary == EncodedPacketBoundary.AccessUnit)
            {
                if (decoder is ILiveVideoRestart restart)
                {
                    return new(restart.ResetPictures, restart.PrepareRestart, awaitStart);
                }
                if (factory is IRandomAccessDecoderFactory access)
                {
                    return new(decoder.Reset, access.CreateRandomAccessInspector(stream).IsRandomAccess, awaitStart);
                }
            }
            if (dropLate)
            {
                throw new NotSupportedException("Dropping late video requires independently verifiable access units.");
            }
            return null;
        }
    }
}
