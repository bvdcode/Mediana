// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana.Streaming.Hls
{
    internal static class HlsAudioProbe
    {
        public static async ValueTask<HlsAacEncoding> PrepareAsync(IContainerCueIndex index, MediaBufferAllocator allocator,
            HlsVodOptions options, CancellationToken token)
        {
            int stream = options.AudioStreamIndex!.Value;
            for (int i = 0; i < index.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                await using ContainerCueWindow first = await index.OpenWindowAsync(i, i + 1, token).ConfigureAwait(false);
                if (first.Reader.GetPacketCount(stream) == 0) { continue; }
                for (int end = index.Count; end > i + 1; end--)
                {
                    token.ThrowIfCancellationRequested();
                    await using ContainerCueWindow last = await index.OpenWindowAsync(end - 1, end, token).ConfigureAwait(false);
                    if (last.Reader.GetPacketCount(stream) != 0)
                    {
                        return await PrepareAsync(first.Reader, last.Reader, allocator, options, token).ConfigureAwait(false);
                    }
                }
                return await PrepareAsync(first.Reader, first.Reader, allocator, options, token).ConfigureAwait(false);
            }
            throw new NotSupportedException("The selected audio stream is empty.");
        }

        public static async ValueTask<HlsAacEncoding> PrepareAsync(IIndexedPacketTimingReader first,
            IIndexedPacketTimingReader last, MediaBufferAllocator allocator, HlsVodOptions options, CancellationToken token)
        {
            HlsAacPreparation settings = options.AacPreparation!;
            EncodedStreamInfo stream = HlsTrackPlanner.SelectAudio(first.Streams, options)!;
            int number = stream.StreamIndex;
            IAudioDecoderFactory factory = settings.Engine.GetAudioDecoderFactory(stream);
            IRandomAccessInspector? inspector = (factory as IRandomAccessDecoderFactory)?.CreateRandomAccessInspector(stream);
            using MediaDecodePipeline<AudioFrame> pipeline = new(first, factory.Create(stream, allocator), number,
                options.Input.MaxPacketReads, inspector);
            if (!pipeline.CanSeek)
            {
                throw new NotSupportedException("AAC preparation requires indexed decoder restart or bounded preroll.");
            }
            using AudioFrame opening = await pipeline.ReadAsync(token).ConfigureAwait(false)
                ?? throw new NotSupportedException("The selected audio stream has no decoded samples.");
            MediaTimestamp start = opening.Timestamp ?? throw new NotSupportedException("Audio samples require timestamps.");
            int rate = opening.Format.SampleRate;
            MediaTimestamp origin = start.AlignToTickRate(rate);
            long count = last.GetPacketCount(number);
            if (count == 0) { throw new NotSupportedException("The selected audio stream is empty."); }
            using MediaPacket tail = await last.ReadPacketAtAsync(number, count - 1, token).ConfigureAwait(false);
            if (tail.PresentationTime is not MediaTimestamp pts || tail.Duration is not MediaDuration duration)
            {
                throw new NotSupportedException("AAC preparation requires timing for the final audio packet.");
            }
            MediaTimestamp packet = pts.AlignToTickRate(rate);
            long ticks = new MediaTimestamp(duration.Value, duration.TimeBase)
                .Rescale(packet.TimeBase, TimestampRounding.NearestEven).Value;
            if (tail.TryGetSideData(AudioPacketPadding.Kind, out MediaPacketSideDataView padding))
            {
                int trim = Math.Max(0, AudioPacketPadding.Read(padding).Samples);
                ticks = checked(ticks - (long)trim * (packet.TimeBase.Denominator / rate));
                if (ticks < 0) { throw new InvalidDataException("Audio padding exceeds the last packet duration."); }
            }
            MediaTimestamp end = new(checked(packet.Value + ticks), packet.TimeBase);
            if ((first as IContainerPresentationReader)?.GetPresentationRange(number, token) is MediaTimeRange edits)
            {
                if (edits.Start.CompareTo(start) > 0) { start = edits.Start; }
                if (edits.End.CompareTo(end) < 0) { end = edits.End; }
            }
            MediaTimestamp from = SampleBoundary(start, origin, rate, TimestampRounding.Ceiling);
            MediaTimestamp to = SampleBoundary(end, origin, rate, TimestampRounding.NearestEven);
            if (to.CompareTo(from) <= 0) { throw new NotSupportedException("No audible samples remain after container edits."); }
            int? channels = settings.Channels;
            if (channels is null && opening.Format.Channels.Count > 2 && (options.BrowserCompatible || options.RequireAac))
            {
                channels = 2;
            }
            return new(number, factory, opening.Format, new(from, to), settings.Encoder, channels)
            {
                FillGapsWithSilence = settings.FillGapsWithSilence
            };
        }

        private static MediaTimestamp SampleBoundary(MediaTimestamp time, MediaTimestamp origin, int rate,
            TimestampRounding rounding)
        {
            long ticks = checked(time.Rescale(origin.TimeBase, TimestampRounding.NearestEven).Value - origin.Value);
            long samples = new MediaTimestamp(ticks, origin.TimeBase).Rescale(new(1, rate), rounding).Value;
            return new(checked(origin.Value + samples * (origin.TimeBase.Denominator / rate)), origin.TimeBase);
        }
    }
}
