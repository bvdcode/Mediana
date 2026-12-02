# Cold HLS with indexed video groups

December 2, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · Mediana .NET 11
Native AOT (x86-64-v3) · FFmpeg 6.1.1 with libx264 `veryfast`.

Each process reads six seconds of the same AVC/AAC phone MP4 and writes
the fMP4 initialization and first HLS segment to tmpfs. The Mediana runs
use one executable with either the existing pipeline or three indexed
video groups. The indexed arm decodes, prepares and encodes each admitted
closed range independently and emits packets in decode order. AAC is
encoded in both arms. Both engines use two-second output GOPs and target
192 kbit/s stereo AAC.

## Paired results

Values are **existing Mediana / indexed Mediana / FFmpeg**. Metrics are
medians from three rotated rounds. Background CPU is the
maximum estimated activity from other processes on the assigned cores
during any one request.

| Output | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Background CPU (s) |
| --- | ---: | ---: | ---: | ---: |
| Phone, native 1080×1920 at 30 fps on two P cores | 5.573 / 5.149 / 4.437 | 9.79 / 9.88 / 8.33 | 167.38 / 151.75 / 304.16 | 1.40 |
| Phone, native 1080×1920 at 30 fps on two E cores | 6.364 / 6.492 / 6.314 | 11.80 / 12.17 / 12.05 | 138.00 / 155.75 / 304.38 | 0.18 |
| Phone, 1080×1920 to 720×1280 at 30 fps on two P cores | 4.815 / 3.739 / 3.006 | 6.94 / 6.89 / 4.98 | 63.50 / 121.12 / 196.32 | 2.06 |

A second pair of P cores (2 and 4) reproduces the scaled latency reduction.
The native change is smaller on this pair. The E-core comparison remains
above six seconds for both Mediana modes and shows no median speedup.

| Output | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Background CPU (s) |
| --- | ---: | ---: | ---: | ---: |
| Native 1080×1920 | 4.818 / 4.718 / 4.247 | 8.78 / 8.79 / 7.74 | 150.62 / 149.50 / 304.54 | 0.51 |
| Scaled to 720×1280 | 4.377 / 3.806 / 2.646 | 6.15 / 6.30 / 4.52 | 64.50 / 124.25 / 196.74 | 0.60 |

The two P-core pairs reduce scaled elapsed time by 13.1–22.3% at
unchanged output. At 720×1280 the indexed mode raises peak RSS by
58–60 MiB, reaching 121–124 MiB compared with 196–197 MiB for FFmpeg.

On E cores 8 and 9, three pairs reduce elapsed time from 3.50 to 3.15 s
for a 1920×1080 recording scaled to 1280×720 and from 2.26 to 2.11 s
for a 1280×720 camera recording scaled to 960×540. A lighter input with
aligned GOPs changes from 0.98 to 1.03 s. A synthetic input with unaligned
GOPs uses the ordinary pipeline and stays at about 1.85 s. Output bytes
match across these pairs, and all four segments decode independently.

## Indexed groups confirmed by worker counts

Three new rotated rounds on physical E cores 8 and 9 compare buffered
and indexed calls from the same Native AOT executable with FFmpeg. Each
indexed request completes three workers of 60 pictures each. Every
Mediana request reads 15,437,139 input bytes in 469 physical reads,
including container opening.

| Output | Mode | Elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | --- | ---: | ---: | ---: |
| Native 1080×1920 | Mediana buffered | 6.895 | 12.59 | 140.00 |
| Native 1080×1920 | Mediana indexed | 7.118 | 13.38 | 150.88 |
| Native 1080×1920 | FFmpeg/libx264 veryfast | 6.633 | 12.61 | 304.48 |
| Scaled to 720×1280 | Mediana buffered | 5.346 | 8.33 | 62.25 |
| Scaled to 720×1280 | Mediana indexed | 4.400 | 8.49 | 119.38 |
| Scaled to 720×1280 | FFmpeg/libx264 veryfast | 3.739 | 6.96 | 196.39 |

Indexing reduces scaled elapsed time by 17.7%. The native call adds
3.2% elapsed time with indexing in this cohort. Buffered and indexed
output match byte for byte on both sizes. FFmpeg independently verifies
180 video pictures and 283 AAC packets per output, exact normalized
picture PTS and strictly increasing DTS on both tracks.
[Measurements and output checks](verified-groups.jsonl).

On an 18-second input assembled from closed ranges, sequential requests
and requests in order 0, 2, 1, 0 produce identical fragments at both
sizes. Each of the six fragments decodes independently with audio.
On the six-second input, cancellation at physical reads 4, 24 and 160
releases the allocated leases. All retries reproduce the first fragment.

### Processing benchmark on two P cores

The Native AOT processing benchmark confirms one video decoder
per buffered request and three per indexed request. Three rotated rounds
on P cores 2 and 4 give the following medians.

| Output | Mode | Elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | --- | ---: | ---: | ---: |
| Native 1080×1920 | Mediana buffered | 4.988 | 9.19 | 148.12 |
| Native 1080×1920 | Mediana indexed | 5.197 | 9.77 | 151.00 |
| Native 1080×1920 | FFmpeg/libx264 veryfast | 4.767 | 8.48 | 304.67 |
| Scaled to 720×1280 | Mediana buffered | 4.884 | 7.15 | 67.38 |
| Scaled to 720×1280 | Mediana indexed | 3.688 | 6.84 | 119.50 |
| Scaled to 720×1280 | FFmpeg/libx264 veryfast | 2.886 | 4.87 | 196.47 |

Both native modes finish within six seconds. For the scaled request,
indexing saves 24.5% elapsed time and adds 52.12 MiB peak RSS.
The files match the corresponding E-core fingerprints, with 180 video
pictures and 283 AAC packets and the same verified clocks.
The comparison register uses these worker-count cohorts on both core
types. The initial cohorts above keep separate case IDs in the
[measurements](measurements.jsonl) and [validation](validation.jsonl).

### Zero motion search range

Three rotated fresh-process rounds on E cores 10 and 11 use the same
linked processing benchmark and three indexed closed GOPs. The second
Mediana arm passes `--motion-search-range 0` with Fast CABAC QP27. The
original range is 16 pixels. FFmpeg uses libx264 `veryfast`, CRF23.08.
All arms encode AAC with the same channel count and target bitrate.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Init and fragment bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, range 16 | 6.707 | 13.15 | 153.00 | 2,414,294 | 46.738562 | 0.984344 |
| Mediana, range 0 | 5.526 | 10.79 | 128.00 | 2,898,003 | 46.617701 | 0.984180 |
| FFmpeg/libx264 veryfast | 7.706 | 12.39 | 301.42 | 2,778,138 | 46.555174 | 0.984460 |

The zero-range arm uses 17.6% less elapsed time and 17.9% less CPU time
than the range-16 control. It increases initialization and fragment bytes
by 20.0%. Compared with libx264, it uses 28.3% less elapsed time and
12.9% less CPU time at 0.063 dB higher PSNR and 4.3% more bytes.
Each arm repeats its own complete output hash. All outputs contain 180
video pictures and 283 AAC packets with increasing DTS and exact normalized
picture PTS. The zero-range replay at 1280×720 and 960×540 independently
decodes every six-second fragment and reproduces the same bytes for
reverse and repeated requests.

### Integer motion search

Three rotated fresh-process rounds on E cores 10 and 11 use the same
linked benchmark with standard quarter-pixel search and
`--integer-motion-search`. Both Mediana arms use a 16-pixel search range,
three indexed groups, QP27 at native size and QP29 at the scaled size.
FFmpeg uses libx264 `veryfast` at CRF23.08 and CRF23.21, respectively.

| Output | Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Init and fragment bytes | PSNR (dB) | SSIM |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Native 1080×1920 | Mediana, quarter-pixel | 7.109 | 13.61 | 150.00 | 2,414,294 | 46.738562 | 0.984344 |
| Native 1080×1920 | Mediana, integer | 6.368 | 12.12 | 153.00 | 2,440,691 | 46.648755 | 0.984215 |
| Native 1080×1920 | FFmpeg | 6.885 | 13.12 | 303.17 | 2,778,138 | 46.555174 | 0.984460 |
| Scaled to 720×1280 | Mediana, quarter-pixel | 4.670 | 8.91 | 123.62 | 853,709 | 46.420742 | 0.985276 |
| Scaled to 720×1280 | Mediana, integer | 4.408 | 8.71 | 123.62 | 884,601 | 46.273860 | 0.985113 |
| Scaled to 720×1280 | FFmpeg | 4.183 | 7.69 | 195.45 | 948,444 | 46.433973 | 0.985655 |

At native size, integer motion search reduces elapsed time by 10.4%
and CPU time by 10.9%, with 1.1% more bytes and 0.090 dB lower PSNR than
quarter-pixel search. Scaled elapsed time falls 5.6%, with 3.6% more bytes
and 0.147 dB lower PSNR. Compared with FFmpeg, integer search uses 7.5%
less elapsed time, 7.6% less CPU and 49.5% less peak memory at native size.
At the scaled size it uses 5.4% more elapsed time, 13.3% more CPU and
36.7% less peak memory. Each arm repeats its own complete hash, and
independent decoding verifies 180 pictures, 283 AAC packets and both
track clocks. Reverse and repeated requests reproduce all six fragments
at 1280×720 and 960×540 with identical audio packets and clocks.
[Measurements](measurements.jsonl) and [validation](validation.jsonl).

### Full-pixel reference storage

Full-pixel search reserves the padded integer samples and the coarse pyramid
when the search range uses it. It no longer reserves half-pixel planes or
filter workspace. Three fresh-process rounds on E cores 8 and 9 use identical
encoder settings in both Mediana builds. Values are **previous Mediana /
current Mediana / FFmpeg**.

| Output | Elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | ---: | ---: | ---: |
| Native 1080×1920 | 5.481 / 5.557 / 6.666 | 10.75 / 10.85 / 12.75 | 153.38 / 135.00 / 300.79 |
| Scaled to 720×1280 | 4.138 / 4.400 / 3.990 | 7.99 / 8.51 / 7.47 | 123.62 / 115.50 / 195.85 |

The Mediana builds produce identical initialization and fragment bytes at
both sizes, including all 180 video and 283 AAC samples with the same clocks.
Native peak RSS drops by 18.38 MiB with a 1.4% elapsed increase. Scaled peak
RSS drops by 8.12 MiB with a 6.3% elapsed increase.

Three separate paired rounds across portrait, scaled portrait, a 1080p
recording with cuts, 540p synthetic HLS and an 865-frame 720p film excerpt
reproduce all complete output fingerprints. Peak RSS decreases on all five
cases, by 1.75–21.38 MiB. CPU ranges from a 6.0% decrease on the cut segment
to a 4.9% increase on the film. A paired quarter-pixel control on the portrait
matches all bytes and changes elapsed time from 6.52 to 6.53 s.
[Cross-check measurements](integer-storage-cross-checks.jsonl).

### Search modes in the same build

Three rotated fresh-process rounds compare quarter-pixel and full-pixel
search in one Native AOT executable against FFmpeg/libx264 veryfast on
E cores 8 and 9. Each engine generates a six-second fragmented MP4
segment with 180 video frames and 283 AAC packets.

| Output | Encoder and search | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Output bytes | PSNR (dB) | SSIM |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Native 1080×1920 | Mediana, quarter-pixel | 6.206 | 12.20 | 152.75 | 2,414,294 | 46.739 | 0.984344 |
| Native 1080×1920 | Mediana, full-pixel | 5.805 | 11.28 | 135.00 | 2,440,691 | 46.649 | 0.984215 |
| Native 1080×1920 | FFmpeg/libx264 veryfast | 6.334 | 12.14 | 303.49 | 2,778,138 | 46.555 | 0.984460 |
| Scaled to 720×1280 | Mediana, quarter-pixel | 4.700 | 9.06 | 120.50 | 853,709 | 46.421 | 0.985276 |
| Scaled to 720×1280 | Mediana, full-pixel | 4.590 | 8.71 | 117.62 | 884,601 | 46.274 | 0.985113 |
| Scaled to 720×1280 | FFmpeg/libx264 veryfast | 4.164 | 7.76 | 195.76 | 948,444 | 46.434 | 0.985655 |

Full-pixel search reduces Mediana elapsed time by 6.5% at native size and
2.3% when scaling. Relative to FFmpeg, it takes 8.4% less time and 56%
less peak memory at native size. With scaling it takes 10.2% more time
and 40% less peak memory. The two full-pixel outputs are respectively
12.1% and 6.7% smaller than the corresponding FFmpeg outputs.

Independent decoding verifies the frame count, increasing DTS in both
tracks, source-relative video PTS and initial AAC timing within one
audio frame. All three runs for each engine and size reproduce the same
output bytes. [Measurements](measurements.jsonl) and
[output checks](validation.jsonl).

### B-picture encoding

The same Native AOT benchmark runs three indexed groups with one optional
non-reference B picture between anchors and a B-picture QP offset of 4.
Each output is verified against the original decoded source. Values are
**P-only Mediana / Mediana with B pictures / FFmpeg** medians from three
rotated rounds.

| Output and CPU affinity | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Bytes | PSNR (dB) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Native 1080×1920, E8/9, Mediana QP27 | 6.799 / 5.945 / 6.911 | 13.19 / 11.54 / 12.94 | 156.25 / 169.12 / 303.14 | 2,414,294 / 2,404,648 / 2,778,138 | 46.739 / 45.608 / 46.555 |
| Scaled to 720×1280, E8/9, Mediana QP29 | 4.610 / 4.392 / 4.044 | 8.77 / 8.34 / 7.55 | 123.25 / 133.25 / 195.46 | 853,709 / 921,324 / 948,444 | 46.421 / 45.154 / 46.434 |
| Native 1080×1920, E10/11, Mediana QP27 / QP25 | 7.174 / 6.751 / 7.308 | 13.86 / 12.89 / 13.51 | 152.88 / 171.38 / 303.23 | 2,414,294 / 3,306,704 / 2,778,138 | 46.739 / 46.279 / 46.555 |

The lower B-mode QP improves native PSNR by 0.67 dB compared with the
QP27 B-mode output. It takes 6.75 s and produces 19.0% more bytes than
FFmpeg at 0.28 dB lower PSNR. Full-pixel search achieves higher PSNR with
less work on this source. [Measurements](bidirectional-cases.jsonl).

On the closed-GOP 18-second replay fixture, requests in reverse order
and order 0, 2, 1, 0 reproduce all fragments at 1280×720 and 960×540.
Each segment independently decodes to 144 pictures, of which 69 are B
pictures. The exact presentation starts are 0, 6 and 12 seconds, with
strictly increasing DTS. AAC packet hashes, durations and clocks match
the P-only run. The maximum absolute audio-video start difference is
one AAC frame.

### CPU profile of the indexed requests

Separate 5 ms CPU sampling runs on E cores 10 and 11 use the processing
benchmark executable. The encoder column includes motion search, and
slice decoding includes the residual reading loops. Buffered and indexed
playback fragments match byte for byte for both profiled geometries.

| Output | Total sampled CPU (s) | H.264 encoder macroblocks (s) | H.264 slice decoding (s) | Motion search (s) | Area resizing (s) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Native 1080×1920 | 12.640 | 5.490 | 2.645 | 2.500 | — |
| Scaled to 720×1280 | 9.640 | 2.455 | 2.925 | 0.995 | 0.280 |

The two CABAC residual loops account for 1.245 and 1.365 inclusive CPU
seconds respectively. Scaling lowers output encoder CPU while the
source decoding cost remains in both requests.

### Profile with compact full-pixel search

The same linked executable uses the two search modes on P cores 2 and 4.
All four outputs reproduce the fingerprints of the corresponding timed
runs. Values are **quarter-pixel / full-pixel** sampled CPU seconds.
Motion search is included in video encoding.

| Output | Total | Video encoding | Source slice decoding | Motion search | Area resizing |
| --- | ---: | ---: | ---: | ---: | ---: |
| Native 1080×1920 | 10.560 / 9.795 | 4.875 / 4.145 | 2.265 / 2.305 | 2.390 / 1.495 | — |
| Scaled to 720×1280 | 7.325 / 7.135 | 1.925 / 1.660 | 2.200 / 2.230 | 0.915 / 0.615 | 0.210 / 0.265 |

Encoding remains the largest sampled stage at native size. After scaling,
source slice decoding consumes more CPU than output encoding and accounts
for 31% of the full-pixel run. [Samples and output checks](compact-profile.json).

## CABAC decode lookahead

A wider CABAC arithmetic state reads more of the existing EBSP reservoir
per refill. Values are **22-bit state / 54-bit state / FFmpeg** medians of
three rotated rounds on the same physical core pair. Both Mediana arms
use the buffered video path with a 60-frame limit. The video quality and
segment bytes match the indexed results above. This comparison ran on a
shared host with different background activity from the indexed runs.

| HLS output | CPU affinity | Elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | --- | ---: | ---: | ---: |
| Native 1080×1920 | E 10, 11 | 7.313 / 7.104 / 6.804 | 13.620 / 13.160 / 12.990 | 125.625 / 141.000 / 304.332 |
| Native 1080×1920 | P 2, 4 | 6.432 / 6.232 / 5.451 | 11.240 / 10.950 / 10.100 | 164.750 / 166.875 / 304.645 |
| Scaled to 720×1280 | E 10, 11 | 6.135 / 5.893 / 4.139 | 9.420 / 9.310 / 7.780 | 63.375 / 63.375 / 197.027 |
| Scaled to 720×1280 | P 2, 4 | 5.069 / 5.095 / 3.195 | 7.380 / 7.240 / 5.520 | 63.375 / 63.625 / 196.758 |

The wider state reduces native portrait CPU time by 2.6–3.4% and scaled
portrait CPU time by 1.2–1.9%. Native elapsed time decreases by about 3%
on both pairs, with mixed results after scaling. The independently linked
product also emits the same complete segments on the landscape-cut and
camera recordings.

An additional native portrait run on E cores 10 and 11 uses the linked
product as the 54-bit arm. The three median times are
6.365 / 6.179 / 5.914 s elapsed and
11.59 / 11.35 / 11.29 s CPU, with
159.88 / 148.12 / 304.76 MiB peak RSS.
The Mediana product takes 6.18 s to produce the six-second segment on
this core pair with buffered video. [Measurements and output checks](cabac-lookahead.json).

## Media readback

Both Mediana modes reproduce identical initialization and media bytes
for every timed request. Independent decoding verifies 180 pictures
and 283 AAC packets per output. Both tracks have increasing DTS, and
normalized picture PTS match the source 30 fps timeline exactly. Initial
audio/video separation is 21.333 ms in Mediana and 21.016 ms in FFmpeg.

| Output | Source PSNR (dB) | SSIM | AVC payload bytes | Initialization + fragment bytes |
| --- | ---: | ---: | ---: | ---: |
| Native 1080×1920 | 46.738562 / 46.555174 | 0.984344 / 0.984460 | 2,263,533 / 2,628,205 | 2,414,294 / 2,778,138 |
| Scaled 720×1280 | 46.420742 / 46.433973 | 0.985276 / 0.985655 | 702,949 / 798,513 | 853,709 / 948,444 |

Quality and size values are **Mediana / FFmpeg**. For scaling, the source
quality reference is the independently decoded input resized with FFmpeg's
area filter. The timed operations both perform scaling.

Each Mediana mode makes 463 physical reads during a request on the
scaled phone and cut inputs. Cancellation at physical reads 4, 24, 96 and 160 leaves the
destination empty and releases the allocated leases. Every retry on the
same session reproduces the first fragment byte for byte.

[Individual measurements](measurements.jsonl) · [Decoded output checks](validation.jsonl) ·
[Build, input hash and settings](metadata.json) · [Cold HLS benchmark command](../../../../benchmarks/Mediana.ProcessingBenchmarks/README.md#cold-hls-transcoding) ·
[Earlier HLS comparison](../2026-12-02-hls-chroma/README.md)
