# Decoding 5472×3648 H.264 in AVI

The 2,104,458,076-byte AVI contains progressive Constrained Baseline H.264 at 267/50 fps with no audio. The measured frames use 20 row-aligned CAVLC slices per picture. Its first two key packets are at frames 0 and 250. Tests use two physical P cores of an Intel Core i5-12450H under Linux x64. Mediana uses a Release Native AOT build with .NET 11.

Three fresh processes per variant run in rotating order. The Mediana operation starts before `OpenVideoAsync` and stops after reading 33 frames and disposing the session. FFmpeg decodes 33 frames to the null output with two decoder threads. No timed run writes decoded pixels. The separate output check matches all 33 frame SHA-256 hashes against FFmpeg and verifies the original presentation timestamps and durations on the 50/267-second clock.

| Decoder | Process elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | ---: | ---: | ---: |
| Mediana before (ec491d90) | 11.67 | 11.69 | 288 |
| Mediana after (bfd84e02) | 3.90 | 7.45 | 288 |
| FFmpeg 6.1.1 | 2.69 | 4.97 | 324 |

The final public-API interval is 3.857–3.983 s across the three runs. It includes opening the AVI, which takes under 2 ms on this file. The baseline uses one core for slice reconstruction. The final decoder schedules row-aligned I/P slices across both cores in shared picture storage. A short-code lookup and direct run placement reduce CAVLC work. SSE4.1 rearranges coefficients in vectors, and SSE2 clips reconstructed samples.

An 83-stop native profile of the baseline placed about 72% of attributed CPU ticks at stack tops inside CAVLC or its VLC/token readers. The profile is used for attribution only. The independent comparison implementation also separates per-slice reconstruction. [FFmpeg H.264 slice decoding](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/h264_slice.c#L2736)

## Sequential MPEG-TS segments

One `OpenVideoAsync` session feeds the first 99 frames to `HlsRenditionEncoder`. The output is 1080×720 H.264 CABAC at QP 26 with a six-second target interval. Each actual segment duration is 33 × 50/267 s, or 6.180 s. Segment availability is measured when the next segment opens, or when the final write and playlists complete. The first timing includes opening the AVI.

| Segment | Elapsed, median (s) | Elapsed, maximum (s) | CPU, median (s) | Frames |
| --- | ---: | ---: | ---: | ---: |
| 0 | 5.22 | 5.41 | 8.85 | 33 |
| 1 | 5.05 | 5.09 | 8.27 | 33 |
| 2 | 4.76 | 5.08 | 7.73 | 33 |

FFmpeg decodes all nine files independently. Each starts with a keyframe. The timestamps cover all 99 source instants in order with the MPEG-TS writer’s one-second offset and at most half a 90 kHz tick of rounding. Repeated runs produce identical segment bytes. The sequential input keeps decoder references across segment boundaries. Independent requests into this source GOP have separate preroll costs.

## Reproduction

Build the Native AOT operation comparison and run the bounded decode on physical cores appropriate to the host. Use `frames.sha256` only for a separate correctness run.

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations -c Release -r linux-x64 \
  -p:PublishAot=true -o artifacts/avi-decode
taskset -c 2,4 artifacts/avi-decode/Mediana.OperationComparison video-decode-count input.avi 33
taskset -c 2,4 artifacts/avi-decode/Mediana.OperationComparison video-decode-count input.avi 33 frames.sha256
taskset -c 2,4 ffmpeg -nostdin -v error -threads 2 -i input.avi -frames:v 33 \
  -an -fps_mode passthrough -f null -
```

Use one rendition and pass the first 99 decoded frames in source order for the sequential package.

```csharp
await using VideoSession video = await engine.OpenVideoAsync(source, allocator, new(), 0);
HlsRenditionOptions options = new()
{
    VideoProfiles = [new(1080, new() { EntropyCoding = H264EntropyCoding.Cabac, Quantizer = 26 })],
    TargetDuration = new(6, new(1, 1)),
    FramePreparation = new() { ColorResolver = VideoColorPolicy.ResolveForEncoding }
};
await HlsRenditionEncoder.EncodeAsync(FirstFrames(video), video.Stream, output, options, allocator);

static async IAsyncEnumerable<VideoFrame> FirstFrames(VideoSession video)
{
    for (int index = 0; index < 99; index++)
    {
        yield return await video.ReadFrameAsync() ?? throw new InvalidDataException("Unexpected end of video.");
    }
}
```

[Raw measurements, source fingerprint and decoded checks](measurements.json)
