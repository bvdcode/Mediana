# H.264 in AVI · indexing and frame selection

[AVI reader](../../../avi.md) · [Earlier MXF and AVI trials](../2026-12-15-mxf/README.md)

[Updated AVI, MXF and Matroska measurements with compact indexes and direct packet delivery](packet-delivery.md)

[H.264 timing and packet delivery after caching the active parameter sets](../2026-12-15-mxf/clip-headers.md#in-memory-avi-and-op1a)

Mediana `3b221536` reduces the cost of opening an AVI by 5–12% against
`577ff760` on nine in-memory inputs. The time to seek and decode a picture
changed by less than 3%. On seven independently verified seeks, Mediana
returned the requested picture 1.11–7.29 times as fast as ManagedCodecs
0.19.0. ManagedCodecs opened every input faster and finished seven of nine
packet-only passes faster.

## Opening on a delayed source

The reader reuses adjacent RIFF declarations, fetches a shorter initial
prefix for non-key chunks and validates the indexed identifiers and lengths.
Nearby H.264 headers share a window by default. With
`AviReadOptions.CoalesceAvcHeaders = false`, the reader avoids fetching
payload between different chunk headers.

Columns show **previous / current default / current separate reads**.
The source wraps a seekable file with a 1 ms asynchronous delay per read.
Values are medians of three fresh processes per case, rotating the order.
Timing ends when the reader returns. Transfer bandwidth is unrestricted.

| Input | Reads | Bytes | Time with 1 ms per request, ms |
|---|---:|---:|---:|
| shot-540.avi | 59 / 53 / 218 | 124284 / 123204 / 14434 | 66.0 / 58.0 / 235.2 |
| shot-720.avi | 78 / 71 / 168 | 153500 / 153424 / 11962 | 86.7 / 77.5 / 182.7 |
| dense.avi | 323 / 315 / 315 | 30812 / 19292 / 19292 | 350.3 / 341.1 / 351.4 |
| lecture.avi | 70 / 63 / 168 | 115064 / 109594 / 11962 | 76.5 / 71.8 / 182.5 |
| interleaved.avi | 232 / 222 / 222 | 25446 / 17766 / 17766 | 252.2 / 240.6 / 241.3 |
| h264-annexb.avi | 25 / 17 / 64 | 6971 / 6970 / 4350 | 28.2 / 19.6 / 71.4 |
| h264-avcc.avi | 25 / 19 / 66 | 6901 / 6900 / 2772 | 28.4 / 21.2 / 73.2 |

Separate reads cut the 720p opening transfer from 153,424 to 11,962 bytes
but increased latency from 77.5 to 182.7 ms. On two 5472×3648 inputs,
the chunks were already far apart. Both new modes read 17,880 bytes across
302 calls for 275 pictures and 6,588 bytes across 59 calls for 45 pictures.
The previous implementation read 28,800 and 8,348 bytes respectively.

## Indexed frame selection

The rest of the tables show **previous Mediana / current Mediana with
default settings / ManagedCodecs 0.19.0**. Release Native AOT, .NET 11
Linux x64 on a Core i5-12450H, logical CPUs 6 and 7. Each process reads
from a seekable stream over the same in-memory file. Peak working set
includes the runtime, input and pooled buffers. Managed allocations include
all threads. Hashing and reference decoding run separately.

Each measurement opens the video, seeks, decodes through the first picture
at or after the requested timestamp, reads one luma value and releases the
session. Each implementation ran 12 times in rotating order with one
warm-up per process. Times are medians. The 25 fps requests were 3,327 ms
for shot-720, 4,785 ms for shot-540 and 5,231 ms for the other inputs.
Both decoders returned display ordinals 84, 120 and 131 respectively.
All visible YUV bytes matched the corresponding sequential FFmpeg decode.

| Source | Wall ms | CPU ms | Allocated bytes | Peak MiB | Reads | Bytes |
|---|---:|---:|---:|---:|---:|---:|
| shot-720.avi | 20.07 / 20.45 / 64.25 | 20.08 / 20.48 / 64.28 | 3725376 / 3725408 / 10388832 | 22.62 / 22.52 / 36.17 | 89 / 82 / 363 | 225362 / 225286 / 179355 |
| shot-540.avi | 18.99 / 18.61 / 20.69 | 18.99 / 18.60 / 20.68 | 2241968 / 2242000 / 5024904 | 22.01 / 21.96 / 24.63 | 81 / 75 / 471 | 179167 / 178087 / 60139 |
| baseline.avi | 2.72 / 2.74 / 8.87 | 2.72 / 2.74 / 8.86 | 905896 / 905752 / 1909008 | 20.07 / 20.12 / 21.79 | 124 / 115 / 552 | 329785 / 328837 / 77458 |
| still.avi | 7.79 / 7.77 / 56.62 | 7.75 / 7.74 / 57.06 | 8086288 / 8086144 / 22139032 | 33.58 / 33.57 / 43.44 | 35 / 27 / 552 | 28883 / 28683 / 9270 |
| dense.avi | 6.21 / 6.20 / 34.23 | 6.20 / 6.18 / 34.19 | 2328672 / 2328528 / 6843488 | 28.33 / 28.25 / 35.17 | 331 / 323 / 602 | 175089 / 163569 / 630599 |
| slides.avi | 7.06 / 7.14 / 29.89 | 7.36 / 7.41 / 29.81 | 3779904 / 3779760 / 9847000 | 24.30 / 24.24 / 35.91 | 94 / 86 / 677 | 245645 / 243611 / 52352 |
| interleaved.avi | 11.92 / 11.63 / 35.20 | 11.92 / 11.60 / 35.18 | 2158000 / 2157856 / 7327088 | 24.92 / 24.93 / 32.46 | 240 / 230 / 1088 | 71165 / 63485 / 1624714 |

Separate reads also returned the same pixels and timestamps on these seven
targets. Including decoding, the 720p seek used 83,824 bytes in 179 reads,
and the 540p seek used 69,317 bytes in 240 reads.

## Opening in memory

Each case uses six independent rounds, rotating the implementations.
Within each process, eight warm-ups precede seven timed batches. Each batch
contains 120 iterations except for the two small repository fixtures (600),
dense (16) and long (6). Results are medians of per-process batch medians.
Mediana uses its shared array pool. The open-only loop includes disposal.
Mediana computes presentation order and verifies restart points during
opening. The comparison measures the cost of each reader's opening API.
Its result does not establish equivalent timing or validation work.

| Input | Wall µs | CPU µs | Allocated bytes | Peak MiB |
|---|---:|---:|---:|---:|
| shot-540.avi | 77.4 / 72.4 / 7.3 | 77.4 / 72.3 / 7.4 | 10992 / 11024 / 8576 | 24.38 / 24.38 / 24.23 |
| shot-720.avi | 64.0 / 60.0 / 6.0 | 63.6 / 60.0 / 6.0 | 11008 / 11040 / 6928 | 24.46 / 24.58 / 23.82 |
| lecture.avi | 66.0 / 61.0 / 5.9 | 65.9 / 61.0 / 5.9 | 10864 / 10896 / 6928 | 24.55 / 24.57 / 23.95 |
| long.avi | 1954.2 / 1814.6 / 152.4 | 1954.8 / 1813.7 / 152.8 | 9712 / 9632 / 183736 | 20.64 / 20.66 / 25.59 |
| baseline.avi | 94.6 / 87.6 / 8.8 | 94.7 / 87.6 / 8.8 | 6920 / 6840 / 10168 | 23.93 / 23.89 / 24.46 |
| h264-avcc.avi | 20.9 / 19.9 / 2.5 | 20.9 / 19.9 / 2.5 | 7440 / 7472 / 3192 | 24.01 / 24.02 / 23.71 |
| h264-annexb.avi | 22.6 / 20.8 / 2.4 | 22.5 / 20.8 / 2.4 | 7368 / 7288 / 3128 | 24.06 / 24.07 / 25.76 |
| dense.avi | 115.3 / 101.4 / 10.6 | 115.7 / 101.5 / 10.6 | 7040 / 6960 / 12352 | 24.12 / 24.13 / 24.45 |
| interleaved.avi | 97.0 / 88.3 / 12.1 | 96.8 / 88.3 / 12.0 | 12608 / 12528 / 15632 | 26.66 / 26.62 / 28.41 |

## Opening and reading all compressed packets

The same protocol includes reading every packet through EOF and disposing
it. For interleaved PCM, Mediana emits 400 total packets and ManagedCodecs
emits 600. Both deliver the same audio bytes, video bytes and track lengths.

| Input | Wall µs | CPU µs | Allocated bytes | Peak MiB |
|---|---:|---:|---:|---:|
| shot-540.avi | 135.6 / 129.3 / 77.4 | 135.6 / 129.3 / 77.4 | 70234 / 70266 / 466328 | 25.06 / 25.14 / 24.27 |
| shot-720.avi | 113.3 / 109.5 / 76.6 | 113.2 / 109.5 / 76.7 | 55450 / 55482 / 605472 | 25.05 / 25.14 / 27.05 |
| lecture.avi | 117.7 / 112.7 / 77.5 | 117.8 / 112.8 / 77.5 | 55306 / 55338 / 648440 | 25.26 / 25.18 / 27.38 |
| long.avi | 3243.8 / 3061.7 / 1416.0 | 3240.9 / 3060.0 / 1414.2 | 1497966 / 1497886 / 2340904 | 28.43 / 28.57 / 29.62 |
| baseline.avi | 168.0 / 157.6 / 97.3 | 168.0 / 157.6 / 97.1 | 81005 / 80925 / 553256 | 25.20 / 25.07 / 26.66 |
| h264-avcc.avi | 32.9 / 30.7 / 13.8 | 32.9 / 30.6 / 13.8 | 21657 / 21689 / 13080 | 24.13 / 24.21 / 25.99 |
| h264-annexb.avi | 34.0 / 32.2 / 13.7 | 34.1 / 32.1 / 13.7 | 21585 / 21505 / 13168 | 24.30 / 24.10 / 25.88 |
| dense.avi | 365.0 / 341.1 / 542.5 | 365.2 / 341.3 / 541.8 | 95840 / 95760 / 5735840 | 30.36 / 30.39 / 32.39 |
| interleaved.avi | 262.7 / 256.4 / 322.6 | 262.6 / 256.4 / 321.9 | 131136 / 131056 / 2833768 | 27.81 / 27.89 / 28.43 |

## Validation and inputs

Across 15 AVI files, per-track SHA-256 hashes over concatenated compressed
packets matched FFmpeg 6.1.1 and ManagedCodecs. Both Mediana modes matched
the previous index on 8,616 video entries across 17 files, including the
two large inputs used for index checks only. Each mode decoded all 8,296
pictures of the other 15 files in display order. Visible bytes matched
FFmpeg exactly. Six additional seeks per file and mode covered the final
frame, midpoint, start, second frame, two-thirds and midpoint again.

- [Annex B and length-prefixed fixtures](../../../../tests/Mediana.Containers.Avi.Tests/Data/h264-fixture.md)
  contain 48 pictures each with B pictures.
- The lecture recordings last 6 seconds at 720p and 8 seconds at 540p.
  The shot variants use the same material re-encoded at 25 fps with
  libx264 veryfast, no B pictures, fixed GOP 25 and two threads.
  The interleaved file adds 48 kHz PCM24 to the 540p video.
- The remaining eight inputs use FFmpeg 6.1.1 and libx264. The commands
  below generate the synthetic cases used for timing and verification.

```sh
makeavi(){
  name="$1"
  input="$2"
  shift 2
  ffmpeg -nostdin -v error -f lavfi -i "$input" -map 0:v -threads 1 -c:v libx264 -pix_fmt yuv420p -g 25 -bf 2 -sc_threshold 0 -fflags +bitexact -flags:v +bitexact "$@" -f avi -y "$name".avi
}
makeavi long testsrc2=size=96x64:rate=25:duration=201
makeavi still color=black:size=1920x1080:rate=25:duration=10 -bf 0 -preset veryfast
makeavi cartoons testsrc=size=320x180:rate=25:duration=20
makeavi mixed testsrc2=size=352x288:rate=25:duration=16
makeavi dense testsrc2=size=960x540:rate=25:duration=12 -preset ultrafast -bf 0
makeavi slides testsrc=size=1280x720:rate=25:duration=15 -profile:v baseline -bf 0 -preset veryfast
makeavi baseline testsrc2=size=352x288:rate=25:duration=10 -bf 0 -profile:v baseline
makeavi high10 testsrc2=size=640x360:rate=25:duration=8 -profile:v high10 -pix_fmt yuv420p10le
```
