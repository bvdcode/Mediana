// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;

using Mediana.Formats.Audio;

namespace Mediana.Codecs.Pcm
{
    internal class PcmDecoder(int streamIndex, PcmConfiguration configuration, MediaBufferAllocator allocator,
        int maxSamplesPerFrame) : AudioPacketDecoder(streamIndex, maxSamplesPerFrame)
    {
        protected override AudioFrame Decode(MediaPacket packet, int maxSamples, CancellationToken cancellationToken)
        {
            if (packet.Data.Length % configuration.BlockAlignment != 0)
            {
                throw new InvalidDataException("The PCM packet does not contain complete sample blocks.");
            }
            int samples = packet.Data.Length / configuration.BlockAlignment;
            if (samples > maxSamples)
            {
                throw new NotSupportedException("The PCM packet exceeds the configured sample limit.");
            }
            using MediaBuffer buffer = DecodeStorage(packet, samples, cancellationToken);
            return new AudioFrame(configuration.Format, samples, buffer, packet.PresentationTime);
        }

        private MediaBuffer DecodeStorage(MediaPacket input, int samples, CancellationToken cancellationToken)
        {
            bool nativeStorage = configuration.SourceBitsPerSample == configuration.Format.BytesPerSample * 8
                && configuration.ValidBitsPerSample == configuration.SourceBitsPerSample
                && !configuration.IsSigned8Bit
                && (configuration.SourceBitsPerSample == 8 || configuration.IsBigEndian != BitConverter.IsLittleEndian);
            if (nativeStorage)
            {
                return input.RetainData();
            }
            using WritableMediaBuffer writable = allocator.Allocate(configuration.Format.GetBufferSize(samples));
            ConvertSamples(input.Data.Span, writable.Memory.Span, cancellationToken);
            return writable.Publish();
        }

        private void ConvertSamples(ReadOnlySpan<byte> source, Span<byte> destination, CancellationToken cancellationToken)
        {
            int sourceBytes = configuration.SourceBitsPerSample / 8;
            int targetBytes = configuration.Format.BytesPerSample;
            const int blockSamples = 4096;
            int padding = targetBytes * 8 - configuration.ValidBitsPerSample;
            bool swap = configuration.IsBigEndian == BitConverter.IsLittleEndian;
            while (!source.IsEmpty)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(blockSamples, source.Length / sourceBytes);
                ReadOnlySpan<byte> input = source[..(count * sourceBytes)];
                Span<byte> output = destination[..(count * targetBytes)];
                if (sourceBytes == 3)
                {
                    Expand24(input, MemoryMarshal.Cast<byte, uint>(output), configuration.IsBigEndian);
                }
                else if (configuration.IsSigned8Bit)
                {
                    for (int i = 0; i < input.Length; i++)
                    {
                        output[i] = (byte)(input[i] ^ 0x80);
                    }
                }
                else if (swap && sourceBytes > 1)
                {
                    Reverse(input, output, sourceBytes);
                }
                else
                {
                    input.CopyTo(output);
                }
                if (configuration.ValidBitsPerSample != configuration.SourceBitsPerSample)
                {
                    ValidatePadding(output, targetBytes, padding);
                }
                source = source[input.Length..];
                destination = destination[output.Length..];
            }
            cancellationToken.ThrowIfCancellationRequested();
        }

        private static void Reverse(ReadOnlySpan<byte> source, Span<byte> target, int width)
        {
            switch (width)
            {
                case 2:
                    BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<byte, ushort>(source), MemoryMarshal.Cast<byte, ushort>(target));
                    break;
                case 4:
                    BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<byte, uint>(source), MemoryMarshal.Cast<byte, uint>(target));
                    break;
                case 8:
                    BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<byte, ulong>(source), MemoryMarshal.Cast<byte, ulong>(target));
                    break;
                default:
                    throw new InvalidOperationException("The PCM storage size is invalid.");
            }
        }

        private static void Expand24(ReadOnlySpan<byte> input, Span<uint> output, bool bigEndian)
        {
            int index = 0;
            if (BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated)
            {
                // Insert a zero low byte to left-align each of four packed samples.
                Vector128<byte> order = bigEndian
                    ? Vector128.Create((byte)255, 2, 1, 0, 255, 5, 4, 3, 255, 8, 7, 6, 255, 11, 10, 9)
                    : Vector128.Create((byte)255, 0, 1, 2, 255, 3, 4, 5, 255, 6, 7, 8, 255, 9, 10, 11);
                for (; index * 3 <= input.Length - Vector128<byte>.Count; index += Vector128<uint>.Count)
                {
                    Vector128<byte> packed = Vector128.Create(input[(index * 3)..]);
                    Vector128.Shuffle(packed, order).AsUInt32().CopyTo(output[index..]);
                }
            }
            for (; index < output.Length; index++)
            {
                int start = index * 3;
                uint word = bigEndian
                    ? (uint)(input[start] << 16 | input[start + 1] << 8 | input[start + 2])
                    : (uint)(input[start] | input[start + 1] << 8 | input[start + 2] << 16);
                output[index] = word << 8;
            }
        }

        private static void ValidatePadding(ReadOnlySpan<byte> output, int width, int padding)
        {
            uint mask = (1u << padding) - 1;
            switch (width)
            {
                case 1:
                    RequireZeroBits(output, (byte)mask);
                    break;
                case 2:
                    RequireZeroBits(MemoryMarshal.Cast<byte, ushort>(output), (ushort)mask);
                    break;
                case 4:
                    RequireZeroBits(MemoryMarshal.Cast<byte, uint>(output), mask);
                    break;
                default:
                    throw new InvalidOperationException("Only integer PCM supports unused precision bits.");
            }
        }

        private static void RequireZeroBits<T>(ReadOnlySpan<T> samples, T mask) where T : unmanaged, IBinaryInteger<T>
        {
            foreach (T sample in samples)
            {
                if ((sample & mask) != T.Zero)
                {
                    throw new InvalidDataException("Unused PCM precision bits must be zero.");
                }
            }
        }
    }
}
