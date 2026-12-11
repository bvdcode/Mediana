// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Text;
using Mediana.Codecs.Av1;
using Mediana.Containers.Ivf;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    internal static class IvfTestInput
    {
        public static async Task<byte[]> ReadWrappedAv1Async(string root)
        {
            byte[] encoded = await File.ReadAllBytesAsync(Path.Combine(root, "yuvNoise32.obu"));
            byte[] bytes = new byte[44 + encoded.Length];
            WriteHeader(bytes, "AV01", 32, 32, 1);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(32), (uint)encoded.Length);
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(36), 30);
            encoded.CopyTo(bytes, 44);
            return bytes;
        }

        public static async Task VerifyAv1Async(IByteSource source)
        {
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new IvfReaderFactory())
                .AddVideoDecoder(new Av1DecoderFactory())
                .Build();
            await using VideoSession session = await engine.OpenVideoAsync(source);
            using VideoFrame frame = await session.ReadFrameAsync()
                ?? throw new InvalidDataException("The IVF stream did not yield its AV1 frame.");
            if (frame.Format.Width != 32 || frame.Format.Height != 32
                || frame.Timestamp != new MediaTimestamp(30, new(1001, 30000)) || frame.Duration is not null)
            {
                throw new InvalidDataException("The decoded IVF frame has unexpected dimensions or timing.");
            }
            using VideoFrame? extra = await session.ReadFrameAsync();
            if (extra is not null)
            {
                throw new InvalidDataException("The IVF stream yielded more than one frame.");
            }
        }

        public static void WriteHeader(Span<byte> bytes, string fourCc, ushort width, ushort height, uint count)
        {
            "DKIF"u8.CopyTo(bytes);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes[6..], 32);
            Encoding.ASCII.GetBytes(fourCc.AsSpan(), bytes.Slice(8, 4));
            BinaryPrimitives.WriteUInt16LittleEndian(bytes[12..], width);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes[14..], height);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[16..], 30000);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[20..], 1001);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[24..], count);
        }
    }
}
