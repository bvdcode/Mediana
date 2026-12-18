// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.NativeTests
{
    internal static class NativeMediaFileTests
    {
        internal static async Task RunAsync(string root)
        {
            using FileStream input = File.OpenRead(Path.Combine(root, "avc-aac-on-demand.mp4"));
            MediaInfo info = await MediaFile.ProbeAsync(input);
            using MemoryStream image = new();
            VisualExportResult preview = await MediaFile.ExtractFrameAsync(input, image,
                TimeSpan.FromMilliseconds(250), new() { MaximumWidth = 32 });
            MediaConversionResult conversion = await MediaFile.ConvertAsync(input, Stream.Null,
                new(MediaOutputFormat.MpegTs) { AudioBitRate = 64000 });
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input);
            await session.WriteSegmentAsync(session.SegmentCount - 1, Stream.Null);
            if (input.Position != 0 || info.Streams.Count != 2 || preview.Width != 32 ||
                conversion is not { CopiedVideo: true, CopiedAudio: false } || !session.Plan.CopiesVideo ||
                !session.CreateMediaPlaylist().Contains("#EXTINF", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Automatic file processing returned unexpected track or frame information.");
            }
        }
    }
}
