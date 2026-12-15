// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Mp2;
using Mediana.Codecs.Mpeg2;
using Mediana.Codecs.Pcm;
using Mediana.Containers.MpegTs;
using Mediana.Containers.Wave;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana.Tests
{
    internal static class PlaybackTestData
    {
        public static MediaEngine Engine { get; } = new MediaEngineBuilder()
            .AddContainer(new MpegPsReaderFactory())
            .AddVideoDecoder(new Mpeg1DecoderFactory())
            .AddAudioDecoder(new Mp2DecoderFactory())
            .AddContainer(new WaveReaderFactory())
            .AddAudioDecoder(new PcmDecoderFactory())
            .Build();

        public static ValueTask Unexpected(DecodedMediaFrame frame, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected frame.");

        public static TimeSpan ToTime(MediaTimestamp time) =>
            TimeSpan.FromTicks(time.Rescale(TimeBase.TimeSpanTicks, TimestampRounding.NearestEven).Value);

        public static async Task<TrackingRandomAccessSource> OpenSourceAsync() =>
            new(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.mpg")), maxRead: 97);
    }
}
