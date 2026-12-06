# 5472×3648 H.264 AVI decode and sequential MPEG-TS output

The 2,104,458,076-byte AVI contains progressive H.264 Constrained Baseline with CAVLC, 20 row-aligned slices per picture, YUV420P8 and a 50/267-second frame interval. Measurements use two physical P cores of an Intel Core i5-12450H under Linux x64. Mediana uses the .NET 11 Release Native AOT build with `OptimizationPreference=Speed`. FFmpeg 6.1.1 uses two decoder threads.

## First 33 frames

Each result is the median of three fresh processes run in alternating order. Mediana's API interval starts before `OpenVideoAsync` and ends after the 33rd `ReadFrameAsync`. Process time includes startup and disposal. All timed runs discard the decoded pixels.

| Decoder | API interval (s) | Process elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | ---: | ---: | ---: | ---: |
| Mediana before (0f28466b) | 3.583 | 3.597 | 6.967 | 262 |
| Mediana after | 2.908 | 2.920 | 5.621 | 275 |
| FFmpeg | | 2.577 | 4.783 | 324 |

The updated API interval ranges from 2.858 to 2.930 s. All 33 decoded frame SHA-256 hashes match an independent FFmpeg run. Mediana returns all 33 source presentation instants and durations exactly on the 50/267-second clock.

Two independently encoded 30 fps CAVLC AVI clips at 960×540 and 1920×1080 also match FFmpeg for all 33 checked frames per clip. Both use four slices and enabled deblocking.

A 24-stop native profile of the starting revision attributed 58% of sampled CPU ticks to `H264Cavlc.Read` and `H264CavlcLevels.Read`. Decoding multiple levels and runs from one buffered window reduces bit-reader updates. The level table carries the offset of the next suffix table. SSE4.1 reconstructs two adjacent 4×4 luma blocks at once when both fit the proven 16-bit transform range.

## Three consecutive segments

The first 99 frames from one decode session feed `HlsRenditionEncoder` at 1080×720, H.264 CABAC with QP 26. The source has no audio. Each segment contains 33 frames and represents 6.180 s of source video. A segment is timed until the next segment opens or until the final write and playlists complete. Opening the AVI is included in the first interval.

| Segment | Elapsed median (s) | Elapsed maximum (s) | CPU median (s) | Encoded bytes |
| --- | ---: | ---: | ---: | ---: |
| 0 | 3.981 | 4.439 | 6.744 | 427,888 |
| 1 | 3.858 | 4.461 | 6.492 | 322,232 |
| 2 | 3.681 | 4.408 | 6.180 | 517,752 |

FFmpeg independently decodes all three segments in each trial. Each starts with a keyframe, and all 99 timestamps are in order with the MPEG-TS writer's one-second offset and at most half a 90 kHz tick of rounding. The MPEG-TS bytes match the previous build for each segment.

The FFmpeg decode comparison sets the null output's clock to the AVI's exact frame interval.

```sh
taskset -c 2,4 ffmpeg -nostdin -v error -threads 2 -i input.avi -frames:v 33 -an \
  -vf settb=50/267,setpts=N -enc_time_base 50:267 -fps_mode passthrough -f null -
```

[Reproduction commands and rendition setup](../2026-12-05-avi-6k/README.md#reproduction) · [Individual timings and output checks](measurements.json)
