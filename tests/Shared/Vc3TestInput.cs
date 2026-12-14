// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;
using Mediana.Codecs;
using Mediana.Codecs.Vc3;
using Mediana.Containers.Mp4;
using Mediana.Containers.Vc3;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    internal static class Vc3TestInput
    {
        private static readonly TimeBase Clock = new(1, 25);

        internal static Task VerifyMovAsync(string root) => VerifySequenceAsync(
            Path.Combine(root, "vc3-hqx.mov"), VideoPixelFormat.Yuv422P10, indexed: true,
            [
                "9726D6D6534A9FF5FDBAD2BB0423E90DE8B8D09651348D812D3AB4415752E11D",
                "0CBA0F4F8E3835CACB0306D16830919D779A3F7A611E00905BBD4143E7B879C7",
                "D96330A4A9ED87ECD77C23C2429BD1F945842AF7AE97B41F15F00ACF9D42296E",
            ]);

        internal static Task VerifyElementaryAsync(string root) => VerifySequenceAsync(
            Path.Combine(root, "vc3-lb.vc3"), VideoPixelFormat.Yuv422P8, indexed: false,
            [
                "993C6D28A3DD80B35F391319AF59941DB4AEB1F0AF44247BF27C0DD39BC2E780",
                "8A2412D66AA84B04C95246BA2F862B6C6D0DA3E2E3A33DEA8CA7CF5074098BC7",
                "DC16EAFADB1635B986465D47BCDB8C85B40E967CD4785619EC2179DA58F693EE",
            ]);

        internal static async Task VerifyMatteAsync(string root)
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(root, "vc3-lb.vc3"));
            const int unitSize = 8192;
            MediaBufferAllocator allocator = new(1024 * 1024);
            {
                using VideoFrame color = Decode(input.AsSpan(0, unitSize), StreamFormats.Vc3, allocator);
                using VideoFrame mask = Decode(input.AsSpan(unitSize * 2, unitSize), StreamFormats.Vc3, allocator);
                byte[] packet = new byte[2 * unitSize + sizeof(uint)];
                input.AsSpan(0, unitSize).CopyTo(packet);
                input.AsSpan(2 * unitSize, unitSize).CopyTo(packet.AsSpan(unitSize));
                BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(2 * unitSize), unitSize);
                using VideoFrame alpha = Decode(packet, StreamFormats.Vc3WithAvidAlpha, allocator);
                if (alpha.Planes.Count != 4)
                {
                    throw new InvalidDataException("The Avid VC-3 packet did not expose an alpha plane.");
                }
                for (int row = 0; row < mask.Format.Height; row++)
                {
                    if (!alpha.GetRow(3, row).SequenceEqual(mask.GetRow(0, row)))
                    {
                        throw new InvalidDataException("A VC-3 alpha row disagrees with the matte luma.");
                    }
                    for (int plane = 0; plane < color.Planes.Count; plane++)
                    {
                        if (!alpha.GetRow(plane, row).SequenceEqual(color.GetRow(plane, row)))
                        {
                            throw new InvalidDataException("The VC-3 matte modified the original color planes.");
                        }
                    }
                }
            }
            if (allocator.AllocatedBytes != 0)
            {
                throw new InvalidOperationException("The VC-3 matte decoder retained its media buffers.");
            }
        }

        private static VideoFrame Decode(ReadOnlySpan<byte> payload, EncodedStreamFormat format, MediaBufferAllocator allocator)
        {
            using WritableMediaBuffer writer = allocator.Allocate(payload.Length);
            payload.CopyTo(writer.Span);
            using MediaBuffer data = writer.Publish();
            using MediaPacket packet = new(0, data);
            EncodedStreamInfo stream = new(0, MediaKind.Video, Vc3CodingUnitHeader.CodecId, format, Clock);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new Vc3DecoderFactory().Create(stream, allocator);
            if (decoder.TrySend(packet) != CodecInputStatus.Accepted)
            {
                throw new InvalidOperationException("The VC-3 decoder did not accept a complete packet.");
            }
            return decoder.Receive().Value ?? throw new InvalidDataException("The VC-3 packet did not produce a frame.");
        }

        private static async Task VerifySequenceAsync(string path, VideoPixelFormat format, bool indexed, string[] digests)
        {
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory())
                .AddContainer(new Vc3ReaderFactory(new(25, 1)))
                .AddVideoDecoder(new Vc3DecoderFactory()).Build();
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                if (session.Stream.CodecId != Vc3CodingUnitHeader.CodecId || session.CanSeek != indexed ||
                    session.Stream.DisplayMatrix != VideoDisplayMatrix.Identity)
                {
                    throw new InvalidOperationException("The VC-3 track reader has the wrong packet or seek behavior.");
                }
                for (int index = 0; index < digests.Length; index++)
                {
                    await VerifyFrameAsync(session, format, index, digests[index]);
                }
                if (await session.ReadFrameAsync() is VideoFrame extra)
                {
                    extra.Dispose();
                    throw new InvalidDataException("The VC-3 sequence has an unexpected extra frame.");
                }
                if (indexed)
                {
                    foreach (int index in new[] { 2, 0, 1 })
                    {
                        await session.SeekAsync(new(index, Clock));
                        await VerifyFrameAsync(session, format, index, digests[index]);
                    }
                }
            }
            if (allocator.AllocatedBytes != 0)
            {
                throw new InvalidOperationException("The VC-3 session retained its media buffers.");
            }
        }

        private static async Task VerifyFrameAsync(VideoSession session, VideoPixelFormat format, int index, string digest)
        {
            using VideoFrame frame = await session.ReadFrameAsync() ??
                throw new InvalidDataException("The VC-3 picture is missing.");
            if (frame.Format.Width != 320 || frame.Format.Height != 128 || frame.Format.PixelFormat != format ||
                frame.Timestamp != new MediaTimestamp(index, Clock) || frame.Duration is not MediaDuration duration ||
                new MediaTimestamp(duration.Value, duration.TimeBase) != new MediaTimestamp(1, Clock))
            {
                throw new InvalidDataException("The VC-3 picture dimensions, format or timing differ.");
            }
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int row = 0; row < frame.Planes[plane].Height; row++)
                {
                    hash.AppendData(frame.GetRow(plane, row));
                }
            }
            if (Convert.ToHexString(hash.GetHashAndReset()) != digest)
            {
                throw new InvalidDataException($"The complete VC-3 picture {index} differs from its pixel reference.");
            }
        }
    }
}
