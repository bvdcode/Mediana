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

Each Mediana mode reads 463 media packets from the scaled phone and cut
inputs. Cancellation at physical reads 4, 24, 96 and 160 leaves the
destination empty and releases the allocated leases. Every retry on the
same session reproduces the first fragment byte for byte.

[Individual measurements](measurements.jsonl) · [Decoded output checks](validation.jsonl) ·
[Build, input hash and settings](metadata.json) · [Earlier HLS comparison](../2026-12-02-hls-chroma/README.md)
