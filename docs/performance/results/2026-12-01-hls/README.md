# Cold HLS transcoding

December 1, 2026 · Mediana `7f447bdb`, .NET 11.0.100 SDK and .NET 11.0.0
Native AOT (Linux x64, x86-64-v3) · FFmpeg 6.1.1 with libx264 `veryfast` ·
Intel Core i5-12450H, Ubuntu 24.04.

Each fresh process decoded the first six seconds of AVC/AAC MP4, encoded
H.264 and stereo AAC, and wrote the fMP4 initialization section and segment to
a RAM-backed filesystem. Both processes in a pair used the same two physical
cores. FFmpeg used two video encoder threads. RSS is peak resident memory.
CPU time includes user and system time.

## Time and memory

Values are **Mediana / FFmpeg** medians. The CPU column lists logical IDs on
distinct efficiency (E) or performance (P) cores.

| Six-second workload | CPU affinity | Pairs retained | Elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | --- | ---: | ---: | ---: | ---: |
| Synthetic, scaled to 1280×720 at 24 fps | E 8, 9 | 4/4 | 2.020 / 1.834 | 3.692 / 3.298 | 78.56 / 186.38 |
| Synthetic, native 1920×1080 at 24 fps | E 8, 9 | 4/4 | 2.543 / 2.627 | 4.294 / 4.841 | 92.44 / 296.36 |
| Landscape recording, 1280×720 at 30 fps | E 10, 11 | 4/4 | 2.667 / 2.702 | 4.841 / 4.976 | 80.00 / 170.03 |
| Landscape recording with cuts, 1920×1080 at 30 fps | E 10, 11 | 4/4 | 4.471 / 4.298 | 7.596 / 7.927 | 93.81 / 290.35 |
| Portrait recording, 720×1280 at 30 fps | E 8, 9 | 4/4 | 1.879 / 1.809 | 3.372 / 3.104 | 134.12 / 178.37 |
| Phone recording, 1080×1920 at 30 fps | P 2, 6 | 2/4 | 5.711 / 5.053 | 10.204 / 9.111 | 160.94 / 304.10 |
| Phone recording, 1080×1920 at 30 fps | E 10, 11 | 3/3 | 7.360 / 7.020 | 13.270 / 13.360 | 156.88 / 301.79 |

A pair was retained when both runs stayed within 0.20 CPU-seconds of other
work on the assigned cores, 0.40 CPU-seconds of work on their SMT siblings, and
0.05 CPU-seconds of steal per elapsed second. The medians for the native
1080×1920 recording include two retained P-core pairs and three alternating
pairs on cores 10 and 11. Earlier E-core runs for that recording took
6.740 / 6.623 s on cores 8 and 9, and 7.518 / 7.349 s on cores 10 and 11.

### Elapsed ranges

| Six-second workload | Mediana (s) | FFmpeg (s) |
| --- | ---: | ---: |
| Synthetic, scaled to 1280×720 at 24 fps | 1.974–2.075 | 1.812–1.883 |
| Synthetic, native 1920×1080 at 24 fps | 2.503–2.642 | 2.568–2.761 |
| Landscape recording, 1280×720 at 30 fps | 2.659–2.716 | 2.652–2.702 |
| Landscape recording with cuts, 1920×1080 at 30 fps | 4.381–4.499 | 4.039–4.458 |
| Portrait recording, 720×1280 at 30 fps | 1.843–1.964 | 1.808–1.854 |
| Phone recording, 1080×1920 at 30 fps, P cores | 5.434–5.989 | 4.968–5.137 |
| Phone recording, 1080×1920 at 30 fps, E cores 10 and 11 | 7.200–8.220 | 6.870–7.090 |

## Current synthetic source recheck

The same 18-second input was retested with the linked product using the
54-bit CABAC decoder on two physical E cores (8 and 9). Each process produces
the first six-second fMP4 segment. Values are **Mediana / FFmpeg** medians
from three rounds with the same thread limits. Mediana uses QP34 at 720p and QP32 at 1080p.
Reference CRF was selected against measured PSNR, at 23.2 and 22.4 respectively.

| Output | Elapsed (s) | CPU (s) | Peak RSS (MiB) | AVC bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Scaled 1280×720 | 1.76 / 1.78 | 3.29 / 3.22 | 76.50 / 185.74 | 1,547,553 / 872,480 | 43.172 / 43.210 | 0.993064 / 0.993807 |
| Native 1920×1080 | 2.23 / 2.35 | 3.93 / 4.44 | 92.00 / 297.07 | 4,541,295 / 3,460,966 | 44.345 / 44.439 | 0.994599 / 0.995587 |

Both engines produce all 144 video frames and 283 AAC packets and preserve
the normalized picture timestamps and increasing DTS. The 22- and 54-bit
Mediana decoder builds produce identical bytes at each tested resolution.
[Measurements, settings and playback checks](product-recheck.jsonl).

### Compression with identical 720p input samples

Both x264 runs encode the same 144 prepared luma and chroma frames that
Mediana feeds into its HLS encoder. PSNR and SSIM use those same frames as
the reference. All outputs use a two-second GOP, and x264 scene detection
is disabled. The Main arm also disables B pictures and P subpartitions.
Metrics cover the video stream.

| Encoder | Setting | AVC bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: |
| Mediana Fast CABAC | QP34 | 1,547,553 | 43.863 | 0.993530 |
| x264 veryfast | CRF22.14 | 1,019,278 | 43.874 | 0.994554 |
| x264 veryfast Main with P16×16 | CRF22.38 | 1,151,273 | 43.884 | 0.994321 |

Independent decoding verifies all 144 pictures and exact normalized PTS
in each output. Mediana uses 52% more bytes than x264 veryfast and 34%
more than its Main configuration on the shared input. In the separate
FFmpeg-area comparison, Mediana and x264 Main use 59,767 and 63,593
bytes in key pictures, and 1,487,786 and 898,096 bytes in P pictures.

The decoder's CABAC bit positions separate the 720p P-picture cost by
macroblock type. On the shared samples, the two streams consume about
1,485 and 1,078 kB of P-picture CABAC data. Intra macroblocks within those
pictures account for 394 and 163 kB, respectively. Both streams have the
same picture count and reconstruct exactly the same samples with and
without bit-position measurement.

## Size and quality

Each pair uses a measured quality point within 0.2 dB PSNR of the other
encoder. FFmpeg independently decoded the outputs for PSNR and SSIM against
the same source at the output resolution. Both outputs decoded all 144
synthetic or 180 recorded frames. AVC bytes are summed video packet payloads.
Each timed output matched the digest of its corresponding scored output.

| Six-second workload | Mediana QP / x264 CRF | Parallel frame capacity | AVC bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Synthetic, scaled to 1280×720 at 24 fps | 34 / 21.68 | 0 | 1,248,943 / 1,088,637 | 44.033 / 44.166 | 0.994026 / 0.994870 |
| Synthetic, native 1920×1080 at 24 fps | 32 / 22.4 | 0 | 3,819,560 / 3,460,965 | 44.287 / 44.439 | 0.994762 / 0.995587 |
| Landscape recording, 1280×720 at 30 fps | 30 / 23.69 | 44 | 745,249 / 875,425 | 47.772 / 47.579 | 0.990275 / 0.990554 |
| Landscape recording with cuts, 1920×1080 at 30 fps | 32 / 27 | 0 | 653,973 / 722,375 | 50.120 / 49.953 | 0.995597 / 0.995361 |
| Portrait recording, 720×1280 at 30 fps | 29 / 18.98 | 60 | 1,692,578 / 1,474,166 | 45.198 / 45.369 | 0.990115 / 0.993044 |
| Phone recording, 1080×1920 at 30 fps | 27 / 23.08 | 60 | 2,263,533 / 2,628,204 | 46.739 / 46.555 | 0.984344 / 0.984460 |

The E-core confirmation used the same quality settings and specified a minimum
keyframe interval of 60 for x264. Its measured x264 payload was 2,628,205 bytes.
Both outputs decoded 180 pictures at 30 fps and 283 AAC packets. The A/V
start separation was 21.333 ms for Mediana and 21.016 ms for FFmpeg.

Mediana used Fast CABAC with deblocking. Temporal quantization was enabled
for the first five workloads. The 1080×1920 phone recording used fixed QP.
Frame capacity is the caller's `ParallelVideoFrameCapacity` setting. Zero
selects serial video encoding. The input memory budget was 224 MiB, or
320 MiB for the 1080×1920 phone recording.

Both encoders used two-second GOPs. x264 scene cut detection was disabled.
Only the scaled synthetic workload used area downscaling. Both AAC encoders
targeted 128 kbit/s at 1280 pixels of output width and 192 kbit/s elsewhere.

| Source | SHA-256 |
| --- | --- |
| Synthetic (both output sizes) | `7cafd7b8fed2d40bec7189778154dd0372140dddb222f11a0b931821853aaeb6` |
| Landscape 720p | `a4862478bec5f90b9066e6a64a22feed436d00466d5b1ad9e913ef8231651097` |
| Landscape 1080p with cuts | `c2d8580cd97cd98dc6d6b0389cd47ba028787f669929f986304285fb6ff6f983` |
| Portrait 720×1280 | `557ea12766bd29ea8846395dc84789810a866ff87e134e34e6911ab5bdff210f` |
| Phone 1080×1920 | `1607828bbff97a88273555201127ff8d87df8f596327a352cbc5aad615eb6ef4` |

[Individual measurements](measurements.jsonl) · [Output checks](validation.jsonl) ·
[On-demand HLS API and options](../../../hls-on-demand.md)
