// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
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
            int padding = configuration.SourceBitsPerSample - configuration.ValidBitsPerSample;
            ulong paddingMask = (1UL << padding) - 1;
            for (int offset = 0, output = 0; offset < source.Length; offset += sourceBytes, output += targetBytes)
            {
                if ((offset & 1023) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                ReadOnlySpan<byte> input = source.Slice(offset, sourceBytes);
                Span<byte> sample = destination.Slice(output, targetBytes);
                switch (configuration.Format.SampleFormat)
                {
                    case AudioSampleFormat.Unsigned8:
                        ValidatePadding(input[0], paddingMask);
                        sample[0] = (byte)(input[0] ^ (configuration.IsSigned8Bit ? 0x80 : 0));
                        break;
                    case AudioSampleFormat.Signed16:
                        ushort word = configuration.IsBigEndian
                            ? BinaryPrimitives.ReadUInt16BigEndian(input) : BinaryPrimitives.ReadUInt16LittleEndian(input);
                        ValidatePadding(word, paddingMask);
                        MemoryMarshal.Write(sample, in word);
                        break;
                    case AudioSampleFormat.Signed32:
                        uint integer = sourceBytes switch
                        {
                            3 => configuration.IsBigEndian
                                ? (uint)(input[2] | input[1] << 8 | input[0] << 16) : (uint)(input[0] | input[1] << 8 | input[2] << 16),
                            4 => configuration.IsBigEndian
                                ? BinaryPrimitives.ReadUInt32BigEndian(input) : BinaryPrimitives.ReadUInt32LittleEndian(input),
                            _ => throw new InvalidOperationException("The PCM integer storage size is invalid.")
                        };
                        ValidatePadding(integer, paddingMask);
                        integer <<= (4 - sourceBytes) * 8;
                        MemoryMarshal.Write(sample, in integer);
                        break;
                    case AudioSampleFormat.Float32:
                        uint single = configuration.IsBigEndian
                            ? BinaryPrimitives.ReadUInt32BigEndian(input) : BinaryPrimitives.ReadUInt32LittleEndian(input);
                        MemoryMarshal.Write(sample, in single);
                        break;
                    case AudioSampleFormat.Float64:
                        ulong number = configuration.IsBigEndian
                            ? BinaryPrimitives.ReadUInt64BigEndian(input) : BinaryPrimitives.ReadUInt64LittleEndian(input);
                        MemoryMarshal.Write(sample, in number);
                        break;
                    default:
                        throw new InvalidOperationException("The PCM sample format is invalid.");
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
        }

        private static void ValidatePadding(ulong sample, ulong mask)
        {
            if ((sample & mask) != 0)
            {
                throw new InvalidDataException("Unused PCM precision bits must be zero.");
            }
        }
    }
}
