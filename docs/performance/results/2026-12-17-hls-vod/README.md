# HLS VOD transport rates and segment preflight

[Planning API](../../../hls-vod.md) · [Measured segment durations and sizes](segments.csv)

Mediana `5651d705`, Release, .NET 11.0.1, Ubuntu 24.04 x64, Intel Core
i5-12450H. Both plans copied AVC. Compatible AAC passed through. MP3 and MP2
used registered decoders and AAC-LC at 128 kbit/s with silence filling. The
target was six seconds except for the VBR clip, which requested two seconds
and had six-second cue intervals.

## Rates in bits per second

Estimates use a fresh plan before packet inspection or segment writes. Measured
values use complete MPEG-TS lengths after every segment was written once per
plan. Each pair is peak / average.

| Source | Plan | Segments | Estimated | Measured |
|---|---|---:|---:|---:|
| AVC + AAC | Cues | 122 | 12142043 / 6240017 | 11940006 / 6034303 |
| AVC + AAC | Full | 122 | 12061830 / 6160415 | 11939755 / 6033925 |
| Delayed MP3 | Cues | 3 | 698261 / 681332 | 350100 / 343719 |
| Delayed MP3 | Full | 2 | 527340 / 524637 | 347540 / 343846 |
| VBR AVC | Cues | 2 | 102022 / 100016 | 70688 / 68683 |
| VBR AVC | Full | 2 | 98011 / 95128 | 72192 / 69435 |
| MP2 at 44.1 kHz | Cues | 1 | 412096 / 412096 | 261696 / 261696 |
| MP2 at 44.1 kHz | Full | 1 | 330880 / 330880 | 261696 / 261696 |

The cue estimate for the 536279049-byte input exceeded measured peak by
1.7% and average by 3.4%. On the delayed MP3 clip the initial cue projection
was nearly twice the measured rate. The source extent includes replaced
audio and the estimate reserves the AAC encoder's maximum frame budget.
Only the final rates describe actual output. Cue times and recovered packet
cadence can select different boundaries. The two plans for delayed MP3 cut
at 6 and 12 seconds versus a single cut at 8 seconds.

The request order started with the last, first and middle segments, followed
by the remaining numbers in a permuted order. A separate calculation summed
all bytes and playlist durations, enumerated contiguous windows from 0.5
through 1.5 target durations and rounded rates up to whole bits/s. It matched
the final master attributes for all eight schedules. A Linux x64 Native AOT
client reproduced all 255 segment lengths.

FFmpeg 6.1.1 independently decoded the first, middle and last segments of each
schedule. For each plan type, the decoded video checksums matched 402 source
frames on the large input, 348 on delayed MP3, 48 on VBR AVC and 4 on MP2.
The delayed signal crossed the same threshold at 1500 ms relative to video
start in the input and both outputs. The MP2 input covered 22064 samples,
including 176 in its final packet.

## Input reads before serving the first request

A local random-access source counted requests, bytes returned and distinct
4 MiB source regions below an eight-window 64 KiB read-ahead cache.
Figures are cumulative from opening the Matroska cue index. Each test used
a 10000000-byte transport limit. The fast check inspected the first interval
and screened the remaining intervals from Cues. Creating the master after
this check issued no additional reads.

| Input | Operation | Requests | Bytes read | Regions |
|---|---|---:|---:|---:|
| AVC + AAC, 122 segments | Open plan and estimate rates | 2 | 129033 | 2 / 128 |
| | Fast check | 34 | 2226185 | 2 / 128 |
| | Require all packet bounds | 11356 | 744222738 | 128 / 128 |
| AVC + AC-3, 703 segments | Open cue index | 4 | 262144 | 2 / 375 |
| | Prepare stereo AAC at 192 kbit/s and estimate rates | 137 | 8978432 | 4 / 375 |
| | Fast check | 238 | 15597568 | 4 / 375 |
| | Write segments 702, 0, 351 and 669 | 821 | 53846776 | 10 / 375 |

The fast check returned `Estimated` for both inputs. `verifyAll: true`
confirmed the 122-segment plan with 121 further windows. Overlapping cluster
ranges explain why full verification read more than the file size. The four
AC-3 conversions decoded successfully with FFmpeg.

A separate check of the 122-segment plan at 7611556 bytes opened only
segments 0 and 55. The latter had a packet bound of 9046372 bytes and an
actual size of 8955004 bytes. The check read 10090505 bytes in 154 calls,
touching 5 of 128 regions. A bound over the limit identifies a risk.
Only the subsequent measurement established an actual excess.

## Input SHA-256

| Source | Digest |
|---|---|
| AVC + AAC | `3f670ea74775ba746e246169b56fed99126dc9889bb9d6acca97e239148038f4` |
| Delayed MP3 | `f9ee58214b93ffdf8df836f49b67cea32bff8e19cdecbe9e8d015a3f0fac06f6` |
| VBR AVC | `08d5da1c0989c06c12307b7ed20134e56e9f11ca17e0d7675cdbc258a6e9ac7e` |
| MP2 at 44.1 kHz | `98b569980ea51b8ba712277a639e577e7f2d77dc443ead1a35d92d8ef8ff749f` |
| AVC + AC-3 | `d1aa948d5606e39d22926f45b9c03468b2521ec40e600a770bcf0ac00ecc4129` |
