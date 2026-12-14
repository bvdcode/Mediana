// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Lagarith
{
    internal class LagarithPictureDecoder(EncodedStreamInfo stream, LagarithConfiguration configuration, MediaBufferAllocator allocator)
    {
        private LagarithPictureLayout? rgb;
        private LagarithPictureLayout? rgba;
        private LagarithPictureLayout? yuv422;
        private LagarithPictureLayout? yuv420;

        internal VideoFrame Decode(MediaPacket packet, CancellationToken cancellationToken)
        {
            ReadOnlySpan<byte> input = packet.Data.Span;
            if (input.IsEmpty)
            {
                throw new InvalidDataException("The Lagarith picture is empty.");
            }
            LagarithFrameType type = (LagarithFrameType)input[0];
            LagarithPictureLayout layout = GetLayout(type);
            bool solid = type is LagarithFrameType.Gray or LagarithFrameType.SolidRgb or LagarithFrameType.SolidRgba;
            Span<int> offsets = stackalloc int[layout.Planes.Length + 1];
            if (solid)
            {
                ValidateSolid(input, type);
            }
            else
            {
                ReadOffsets(input, offsets);
            }
            using WritableMediaBuffer writable = allocator.Allocate(layout.BufferSize);
            Span<byte> samples = writable.Span;
            if (solid)
            {
                FillSolid(input, samples, layout.Planes, type);
            }
            else
            {
                DecodePlanes(input, samples, layout.Planes, offsets, type, cancellationToken);
            }
            using MediaBuffer buffer = writable.Publish();
            return new(layout.Format, buffer, layout.Planes, packet.PresentationTime ?? packet.DecodeTime, packet.Duration);
        }

        private LagarithPictureLayout GetLayout(LagarithFrameType type) => type switch
        {
            LagarithFrameType.Yuy2 => yuv422 ??= new(stream, configuration, VideoPixelFormat.Yuv422P8),
            LagarithFrameType.Yv12 => yuv420 ??= new(stream, configuration, VideoPixelFormat.Yuv420P8),
            LagarithFrameType.Rgba or LagarithFrameType.SolidRgba => Rgba(),
            LagarithFrameType.Gray or LagarithFrameType.SolidRgb when configuration.NominalBitsPerPixel == 32 => Rgba(),
            LagarithFrameType.Rgb or LagarithFrameType.UnalignedRgb or LagarithFrameType.Gray or LagarithFrameType.SolidRgb =>
                rgb ??= new(stream, configuration, VideoPixelFormat.GbrP8),
            _ => throw new NotSupportedException($"Lagarith frame type {(byte)type} is not supported."),
        };

        private LagarithPictureLayout Rgba() => rgba ??= new(stream, configuration, VideoPixelFormat.GbraP8);

        private static void DecodePlanes(ReadOnlySpan<byte> input, Span<byte> samples, PlaneLayout[] planes,
            ReadOnlySpan<int> offsets, LagarithFrameType type, CancellationToken token)
        {
            bool rgb = type is LagarithFrameType.UnalignedRgb or LagarithFrameType.Rgb or LagarithFrameType.Rgba;
            for (int coded = 0; coded < planes.Length; coded++)
            {
                token.ThrowIfCancellationRequested();
                int plane = type switch
                {
                    LagarithFrameType.UnalignedRgb or LagarithFrameType.Rgb or LagarithFrameType.Rgba => coded switch
                    {
                        0 => 1,
                        1 => 0,
                        _ => coded,
                    },
                    LagarithFrameType.Yv12 => coded switch
                    {
                        1 => 2,
                        2 => 1,
                        _ => coded,
                    },
                    LagarithFrameType.Yuy2 => coded,
                    _ => throw new InvalidOperationException("Unknown Lagarith plane order."),
                };
                PlaneLayout target = planes[plane];
                Span<byte> channel = Channel(samples, target);
                ReadOnlySpan<byte> data = input[offsets[coded]..offsets[coded + 1]];
                if (LagarithPlaneEntropy.Decode(data, channel, target.RowBytes, rgb, token))
                {
                    LagarithPlanePrediction.Restore(channel, target.RowBytes, rgb, type, plane == 0, token);
                }
            }
            if (rgb)
            {
                ReadOnlySpan<byte> green = Channel(samples, planes[0]);
                AddGreen(Channel(samples, planes[1]), green);
                AddGreen(Channel(samples, planes[2]), green);
            }
        }

        private static void ReadOffsets(ReadOnlySpan<byte> input, Span<int> offsets)
        {
            int planes = offsets.Length - 1;
            int header = 1 + (planes - 1) * sizeof(uint);
            if (input.Length - header < 2 * planes)
            {
                throw new InvalidDataException("The Lagarith channel directory is truncated.");
            }
            offsets[0] = header;
            for (int plane = 1; plane < planes; plane++)
            {
                uint offset = BinaryPrimitives.ReadUInt32LittleEndian(input[(1 + (plane - 1) * sizeof(uint))..]);
                if (offset < (uint)(offsets[plane - 1] + 2) || offset > (uint)(input.Length - 2))
                {
                    throw new InvalidDataException("A Lagarith channel offset is outside the picture.");
                }
                offsets[plane] = (int)offset;
            }
            offsets[^1] = input.Length;
        }

        private static void ValidateSolid(ReadOnlySpan<byte> input, LagarithFrameType type)
        {
            int bytes = type switch
            {
                LagarithFrameType.Gray => 2,
                LagarithFrameType.SolidRgb => 4,
                LagarithFrameType.SolidRgba => 5,
                _ => throw new InvalidOperationException("Invalid Lagarith solid picture type."),
            };
            if (input.Length < bytes)
            {
                throw new InvalidDataException("The solid Lagarith picture is truncated.");
            }
        }

        private static void FillSolid(ReadOnlySpan<byte> input, Span<byte> samples, PlaneLayout[] planes, LagarithFrameType type)
        {
            Channel(samples, planes[0]).Fill(type == LagarithFrameType.Gray ? input[1] : input[2]);
            Channel(samples, planes[1]).Fill(input[1]);
            Channel(samples, planes[2]).Fill(type == LagarithFrameType.Gray ? input[1] : input[3]);
            if (planes.Length == 4)
            {
                Channel(samples, planes[3]).Fill(type == LagarithFrameType.SolidRgba ? input[4] : byte.MaxValue);
            }
        }

        private static Span<byte> Channel(Span<byte> samples, PlaneLayout plane) =>
            samples.Slice(plane.Offset, plane.RowBytes * plane.Height);

        private static void AddGreen(Span<byte> channel, ReadOnlySpan<byte> green)
        {
            int position = 0;
            if (Vector.IsHardwareAccelerated)
            {
                int lanes = Vector<byte>.Count;
                for (; position <= channel.Length - lanes; position += lanes)
                {
                    Vector<byte> sum = new Vector<byte>(channel[position..]) + new Vector<byte>(green[position..]);
                    sum.CopyTo(channel[position..]);
                }
            }
            for (; position < channel.Length; position++)
            {
                channel[position] = (byte)(channel[position] + green[position]);
            }
        }
    }
}
