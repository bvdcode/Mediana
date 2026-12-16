# HLS segment size screening from Matroska Cues

[API and limits](../../../hls-vod.md#screen-segment-sizes-from-cues) · [Per-segment values](segments.csv)

## Source I/O

Mediana `2f7d50c9` copied AVC and targeted six-second MPEG-TS segments using
`HlsVodPlanner.CreateDeferred`. The first input copied AAC. The second converted
AC-3 to stereo AAC at 192 kbit/s with gap filling enabled. Segment numbers start
at zero. Cue spacing determines the actual duration of each interval.

| Audio | Input bytes | Video cues | Segments | Open calls / bytes | Screen calls / bytes | Resolve all calls / bytes |
|---|---:|---:|---:|---:|---:|---:|
| AAC copy | 536279049 | 372 | 122 | 2 / 129033 | 0 / 0 | 11354 / 744093705 |
| AC-3 to AAC | 1570570798 | 1380 | 703 | 4 / 262144 | 0 / 0 | 55491 / 3636658176 |

Calls and returned bytes were counted below an eight-window, 64 KiB per
window read-ahead source over a local file. Opening covers `OpenCueIndexAsync`.
The AC-3 input format was obtained from a separate first-frame decode before
planning. Screening started with an open plan and materialized all estimates
101 times after the first pass. Repeated results matched. Resolving called
`EstimateSizeAsync` once per segment in order, including overlapping ranges.
The packet checks and writes were separate validation passes. Source window
sizes in the CSV are byte extents, independent of buffering and cache hits.

## Predicted and observed output

| Audio | Predicted peak segment | Projected bytes | Actual peak segment | Actual bytes | Median projection / actual |
|---|---:|---:|---:|---:|---:|
| AAC copy | 55 | 9106532 | 55 | 8955004 | 1.035 |
| AC-3 to AAC | 669 | 6184260 | 669 | 5188048 | 1.318 |

| Audio | Limit (MiB) | Cue candidates | Packet bounds over limit | Writes over limit | Missed writes over limit |
|---|---:|---:|---:|---:|---:|
| AAC copy | 4 | 94 | 90 | 87 | 0 |
| AAC copy | 6 | 9 | 9 | 7 | 0 |
| AAC copy | 8 | 1 | 1 | 1 | 0 |
| AC-3 to AAC | 4 | 53 | 15 | 11 | 0 |
| AC-3 to AAC | 6 | 0 | 0 | 0 | 0 |
| AC-3 to AAC | 8 | 0 | 0 | 0 | 0 |

Every segment was written to `Stream.Null` with no output limit. For these
inputs all 825 byte counts fit within the packet bounds and all packet bounds
fit within their cue projections. The source span also includes replaced
audio and other interleaved data. This can lead to extra candidates, especially
when encoding AAC. The cue projections depend on cadence and interleaving.
Only packet verification and the writer enforce an output limit.

## Environment

Ubuntu 24.04 x64, Intel Core i5-12450H, CPUs 0–11, .NET 11.0.1 Release,
one sequential consumer, `DOTNET_PROCESSOR_COUNT=4`. A Linux x64 Native AOT
client with `DOTNET_PROCESSOR_COUNT=3` reproduced both projected peaks and
the same byte counts for the first, middle, last and projected peak segments
of each input. This check covers output sizes and source reads.

Input SHA-256 digests in table order

- `3f670ea74775ba746e246169b56fed99126dc9889bb9d6acca97e239148038f4`
- `d1aa948d5606e39d22926f45b9c03468b2521ec40e600a770bcf0ac00ecc4129`
