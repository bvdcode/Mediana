// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Flac
{
    internal static class FlacPacketEncoder
    {
        private const int LeftSide = 8;
        private const int SideRight = 9;
        private const int MidSide = 10;

        internal static int ScratchBytes(FlacConfiguration configuration, bool linearPrediction) =>
            checked((1 + PlaneCount(configuration.ChannelCount) * (linearPrediction ? 2 : 1)) *
                configuration.MaximumBlockSize * sizeof(long));

        internal static int MaximumBytes(FlacConfiguration configuration, int samples) => FlacFrameHeader.MaximumHeaderBytes +
            sizeof(ushort) + configuration.ChannelCount * (1 + ((samples * configuration.BitsPerSample + 7) >> 3));

        internal static int Write(ReadOnlySpan<byte> pcm, int samples, int frameNumber, int storageBytes, FlacConfiguration config,
            Span<long> scratch, Span<byte> destination, bool linearPrediction, CancellationToken token)
        {
            int channels = config.ChannelCount;
            int planes = PlaneCount(channels);
            Span<long> planar = scratch[..(samples * planes)];
            Span<long> residual = scratch.Slice(samples * planes, samples);
            LoadPlanes(pcm, planar, samples, channels, storageBytes, config.BitsPerSample);
            if (channels == 2)
            {
                for (int i = 0; i < samples; i++)
                {
                    long left = planar[i];
                    long right = planar[samples + i];
                    planar[2 * samples + i] = (left + right) >> 1;
                    planar[3 * samples + i] = left - right;
                }
            }

            Span<FlacSubframePlan> plans = stackalloc FlacSubframePlan[planes];
            int coefficientSlots = linearPrediction ? FlacLinearPredictor.MaximumOrder : 0;
            int residualSlots = linearPrediction ? samples : 0;
            Span<int> coefficients = stackalloc int[planes * coefficientSlots];
            Span<long> linearResiduals = scratch.Slice(samples * (planes + 1), planes * residualSlots);
            for (int plane = 0; plane < planes; plane++)
            {
                int depth = config.BitsPerSample + (channels == 2 && plane == 3 ? 1 : 0);
                plans[plane] = FlacSubframeEncoder.Plan(planar.Slice(plane * samples, samples), depth, residual,
                    coefficients.Slice(plane * coefficientSlots, coefficientSlots),
                    linearResiduals.Slice(plane * residualSlots, residualSlots), token);
            }
            int assignment = channels == 2 ? ChooseStereo(plans) : channels - 1;
            int header = FlacFrameHeader.WriteFixed(destination, config, samples, assignment, frameNumber);
            MsbBitWriter bits = new(destination.Slice(header, destination.Length - header - sizeof(ushort)));
            for (int channel = 0; channel < channels; channel++)
            {
                int plane = (assignment, channel) switch
                {
                    (LeftSide or MidSide, 1) or (SideRight, 0) => 3,
                    (MidSide, 0) => 2,
                    _ => channel
                };
                FlacSubframeEncoder.Write(ref bits, planar.Slice(plane * samples, samples), plans[plane],
                    coefficients.Slice(plane * coefficientSlots, coefficientSlots),
                    linearResiduals.Slice(plane * residualSlots, residualSlots), token);
            }
            int payload = bits.FinishByteAligned();
            if (payload == 0) { throw new InvalidOperationException("FLAC payload exceeded its reserved capacity."); }
            int end = header + payload;
            BinaryPrimitives.WriteUInt16BigEndian(destination[end..], AudioCrc16.Calculate(destination[..end], cancellationToken: token));
            return end + sizeof(ushort);
        }

        private static int PlaneCount(int channels) => channels == 2 ? 4 : channels;

        private static int ChooseStereo(ReadOnlySpan<FlacSubframePlan> plans)
        {
            int independent = plans[0].BitCount + plans[1].BitCount;
            int left = plans[0].BitCount + plans[3].BitCount;
            int right = plans[3].BitCount + plans[1].BitCount;
            int mid = plans[2].BitCount + plans[3].BitCount;
            if (independent <= Math.Min(Math.Min(left, right), mid)) { return 1; }
            if (left <= Math.Min(right, mid)) { return LeftSide; }
            return right <= mid ? SideRight : MidSide;
        }

        private static void LoadPlanes(ReadOnlySpan<byte> pcm, Span<long> planes, int samples, int channels, int bytes, int depth)
        {
            if (bytes == sizeof(short))
            {
                Load(MemoryMarshal.Cast<byte, short>(pcm), planes, samples, channels, 16 - depth);
            }
            else
            {
                Load(MemoryMarshal.Cast<byte, int>(pcm), planes, samples, channels, 32 - depth);
            }
        }

        private static void Load<T>(ReadOnlySpan<T> pcm, Span<long> planes, int samples, int channels, int shift)
            where T : unmanaged, IBinaryInteger<T>
        {
            long discarded = 0;
            for (int channel = 0; channel < channels; channel++)
            {
                Span<long> plane = planes.Slice(channel * samples, samples);
                for (int i = 0; i < samples; i++)
                {
                    long value = long.CreateTruncating(pcm[i * channels + channel]);
                    plane[i] = value >> shift;
                    discarded |= value;
                }
            }
            if ((discarded & ((1L << shift) - 1)) != 0)
            {
                throw new InvalidDataException("The PCM contains nonzero bits below the configured FLAC precision.");
            }
        }
    }
}
