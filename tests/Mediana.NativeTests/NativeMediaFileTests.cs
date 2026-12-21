// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.NativeTests
{
    internal static class NativeMediaFileTests
    {
        internal static async Task RunAsync(string root)
        {
            using FileStream input = File.OpenRead(Path.Combine(root, "avc-aac-on-demand.mp4"));
            const long budget = 32L * 1024 * 1024;
            MediaInfo info = await MediaFile.ProbeAsync(input, new MediaOpenOptions { BufferBudgetBytes = budget });
            MediaEngine decoders = new MediaEngineBuilder().AddAudioVideoDecoders().Build();
            decoders.GetAudioDecoderFactory(info.PrimaryAudioStream ?? throw new InvalidDataException("Missing primary audio track."));
            decoders.GetVideoDecoderFactory(info.PrimaryVideoStream ?? throw new InvalidDataException("Missing primary video track."));
            using MemoryStream image = new();
            VisualExportResult preview = await MediaFile.ExtractFrameAsync(input, image,
                TimeSpan.FromMilliseconds(250), new() { MaximumWidth = 32, BufferBudgetBytes = budget });
            MediaConversionResult conversion = await MediaFile.ConvertAsync(input, Stream.Null,
                new(MediaOutputFormat.MpegTs) { AudioBitRate = 64000 });
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new() { BufferBudgetBytes = budget });
            await session.WriteSegmentAsync(session.SegmentCount - 1, Stream.Null);
            if (input.Position != 0 || info.Streams.Count != 2 || preview.Width != 32 ||
                preview.StreamIndex != info.PrimaryVideoStream.StreamIndex || preview.StreamIndex != session.VideoStream.StreamIndex ||
                info.PrimaryAudioStream.StreamIndex != session.AudioStream?.StreamIndex ||
                conversion is not { CopiedVideo: true, CopiedAudio: false } || !session.Plan.CopiesVideo ||
                !session.CreateMediaPlaylist().Contains("#EXTINF", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Automatic file processing returned unexpected track or frame information.");
            }

            await using MediaHlsSession browser = await MediaFile.OpenHlsAsync(input, new()
            {
                BrowserCompatible = true,
                MaximumWidth = 32,
                SegmentDuration = TimeSpan.FromSeconds(1),
                BufferBudgetBytes = budget
            });
            await browser.CreateMasterPlaylistAsync();
            await browser.DetachInputAsync();
            await browser.WriteSegmentAsync(0, Stream.Null);
            using FileStream next = File.OpenRead(input.Name);
            browser.AttachInput(next);
            await browser.WriteSegmentAsync(1, Stream.Null);
            await browser.DetachInputAsync();
            if (browser.CachedSegmentBytes <= 0 || browser.AllocatedBufferBytes > browser.BufferBudgetBytes ||
                browser.HasInput || next.Position != 0)
            {
                throw new InvalidDataException("HLS session did not preserve the measured segment and input ownership.");
            }
        }
    }
}
