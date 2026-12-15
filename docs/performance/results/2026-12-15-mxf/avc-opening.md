# AVC opening and frame selection in MXF and AVI

The figures compare Mediana 0.1.93, Mediana `260319d4` and ManagedCodecs
0.19.0, in that order. All runs used .NET 11.0.100, Release Native AOT,
Linux x64 and logical CPUs 6 and 7 on a Core i5-12450H. The measurements
separate source latency, in-memory indexing and decoding a requested frame.

## Opening a seekable file

For indexed OP1a AVC, the next element or edit unit bounds the picture
read. One request typically covers the 16-byte key, BER length and the
first 24 bytes of the AVC access unit. The reader checks the track,
length and slice syntax before publishing the index. Longer headers
can extend the read. OP-Atom clips use their own edit-unit offsets.

These are calls to the input stream and bytes returned during opening.
Buffering can change the number of physical reads.

| Input | File bytes | Read calls | Bytes returned |
|---|---:|---:|---:|
| AVC 720p + PCM16 | 1992761 | 472 / 328 / 4460 | 26360 / 20726 / 96823 |
| AVC 540p + PCM24 | 2756153 | 622 / 425 / 5860 | 32290 / 24484 / 104923 |
| MPEG-2 + two PCM24 tracks | 4626489 | 397 / 397 / 4913 | 14917 / 14917 / 572063 |
| AVC + PCM16, 25 pictures | 141369 | 97 / 75 / 960 | 9425 / 8593 / 76465 |
| AVC, three body partitions | 618577 | 1193 / 644 / 11750 | 43551 / 40734 / 140896 |
| AVC, 19 body partitions | 5939987 | 10269 / 5464 / 101052 | 509818 / 321986 / 680143 |
| D-10, three pictures | 646189 | 24 / 24 / 327 | 4480 / 4480 / 72423 |
| D-10, 60 pictures | 12786733 | 138 / 138 / 1980 | 6760 / 6760 / 81030 |
| OP-Atom AVC 720p | 640569 | 169 / 169 / 216 | 19255 / 19255 / 73599 |
| OP-Atom AVC Baseline | 512569 | 269 / 269 / 216 | 27161 / 27161 / 75015 |

The next test inserted a 1 ms asynchronous delay before every read
on a seekable file stream. Values are medians of three runs per Mediana
build, alternating their order. This models serial request latency and
includes scheduler overhead.

| Input | Before, ms | After, ms | Speedup |
|---|---:|---:|---:|
| AVC 720p + PCM16 | 513.8 | 356.9 | 1.44× |
| AVC 540p + PCM24 | 674.6 | 463.9 | 1.45× |
| MPEG-2 + two PCM24 tracks | 432.4 | 431.1 | 1.00× |
| AVC + PCM16, 25 pictures | 107.2 | 84.0 | 1.28× |
| AVC, three body partitions | 1286.6 | 700.2 | 1.84× |
| AVC, 19 body partitions | 11100.6 | 5915.3 | 1.88× |
| D-10, 60 pictures | 153.0 | 154.2 | 0.99× |

## In-memory indexing and packet reads

The [inputs and batch procedure](indexed-body.md#in-memory-performance)
match the preceding experiment. Each number is the median of six process
medians, with rotating order. Times and allocations cover one iteration.
RSS includes the input and pooled storage. The first table covers opening,
selecting all local audio tracks and disposal. The second includes reading
every packet and releasing it. Identical payloads can have different
timestamps when the container index omits picture reordering.
The 48-picture AVI tests used 600 iterations per batch.
The 150-picture AVI used 120.

### Open and dispose

| File | Wall µs | CPU µs | Allocated bytes | Peak MiB |
|---|---:|---:|---:|---:|
| AVC 720p + PCM16 | 84.5 / 82.4 / 64.2 | 84.5 / 82.3 / 64.2 | 19680 / 19792 / 206024 | 25.98 / 25.95 / 27.23 |
| AVC 540p + PCM24 | 113.4 / 108.1 / 74.6 | 113.4 / 108.0 / 74.7 | 19824 / 19936 / 207568 | 26.59 / 26.66 / 27.95 |
| MPEG-2 + two PCM24 tracks | 48.9 / 50.6 / 105.2 | 48.8 / 50.6 / 105.2 | 18944 / 19072 / 703888 | 28.40 / 28.43 / 32.13 |
| AVC + PCM16, 25 pictures | 27.7 / 28.1 / 27.4 | 27.7 / 28.0 / 27.4 | 19551 / 19663 / 133488 | 24.25 / 24.23 / 25.08 |
| AVC, three body partitions | 251.4 / 237.2 / 115.5 | 251.2 / 237.1 / 115.3 | 17080 / 17176 / 284296 | 24.59 / 24.59 / 24.66 |
| AVC, 19 body partitions | 2293.9 / 2086.8 / 1308.7 | 2294.7 / 2084.9 / 1349.5 | 31672 / 31768 / 1523120 | 25.70 / 25.75 / 46.47 |
| D-10, three pictures | 14.0 / 14.7 / 20.3 | 14.0 / 14.8 / 20.3 | 15239 / 15351 / 122136 | 24.64 / 24.70 / 25.23 |
| D-10, 60 pictures | 23.9 / 24.4 / 45.7 | 23.9 / 24.6 / 44.3 | 15200 / 15312 / 140664 | 31.62 / 31.73 / 36.99 |
| OP-Atom AVC 720p | 64.3 / 62.6 / 25.9 | 64.3 / 62.5 / 25.5 | 14816 / 14912 / 166248 | 24.46 / 24.70 / 24.53 |
| AVI 720p, 150 pictures | 73.7 / 68.6 / 6.0 | 73.3 / 68.4 / 6.0 | 10864 / 10864 / 6928 | 24.53 / 24.70 / 23.77 |
| AVI Annex B, 48 pictures | 24.4 / 23.0 / 2.5 | 24.4 / 23.0 / 2.5 | 7368 / 7368 / 3128 | 24.04 / 24.04 / 25.76 |
| AVI length prefixes, 48 pictures | 22.5 / 21.6 / 2.5 | 22.5 / 21.6 / 2.5 | 7440 / 7440 / 3192 | 24.02 / 24.02 / 23.72 |

### Open, read all packets and dispose

| File | Wall µs | CPU µs | Allocated bytes | Peak MiB |
|---|---:|---:|---:|---:|
| AVC 720p + PCM16 | 187.3 / 180.9 / 211.3 | 187.1 / 180.7 / 210.8 | 108741 / 108853 / 1997880 | 27.02 / 26.95 / 27.60 |
| AVC 540p + PCM24 | 243.1 / 235.1 / 288.9 | 242.6 / 235.1 / 287.5 | 138616 / 138728 / 2752032 | 27.74 / 27.80 / 28.35 |
| MPEG-2 + two PCM24 tracks | 219.5 / 219.0 / 516.7 | 219.2 / 218.7 / 515.7 | 130336 / 130464 / 5166200 | 28.52 / 28.58 / 30.34 |
| AVC + PCM16, 25 pictures | 39.7 / 38.5 / 38.1 | 39.6 / 38.5 / 38.0 | 34390 / 34502 / 242288 | 24.38 / 24.46 / 25.77 |
| AVC, three body partitions | 364.2 / 347.9 / 186.5 | 363.9 / 347.5 / 186.5 | 187629 / 187725 / 345432 | 26.05 / 25.98 / 24.57 |
| AVC, 19 body partitions | 3508.4 / 3300.2 / 2155.5 | 3503.0 / 3301.2 / 2146.2 | 1520821 / 1520917 / 3519032 | 31.99 / 32.03 / 47.75 |
| D-10, three pictures | 99.2 / 101.7 / 193.9 | 99.2 / 101.4 / 194.0 | 17351 / 17463 / 780359 | 24.77 / 24.91 / 23.59 |
| D-10, 60 pictures | 1951.8 / 1988.0 / 2856.9 | 1951.0 / 1988.1 / 3162.9 | 57440 / 57552 / 13293651 | 36.33 / 36.44 / 80.73 |
| OP-Atom AVC 720p | 103.1 / 104.3 / 82.2 | 103.0 / 104.2 / 82.1 | 59303 / 59399 / 802504 | 25.27 / 25.30 / 26.38 |
| AVI 720p, 150 pictures | 123.4 / 122.8 / 76.8 | 123.0 / 122.6 / 76.5 | 55306 / 55306 / 648440 | 25.21 / 25.16 / 27.45 |
| AVI Annex B, 48 pictures | 36.1 / 35.3 / 13.8 | 36.1 / 35.3 / 13.7 | 21585 / 21585 / 13168 | 24.17 / 24.16 / 26.04 |
| AVI length prefixes, 48 pictures | 33.9 / 33.2 / 13.6 | 33.9 / 33.2 / 13.6 | 21657 / 21657 / 13080 | 24.13 / 24.19 / 25.92 |

The two recorded OP1a AVC inputs took 3–4% less time to read in full
than in 0.1.93 and 14–19% less time than ManagedCodecs. The synthetic
5,025-picture MXF took 6% less time than in 0.1.93 and 53% longer than
ManagedCodecs. The OP-Atom 720p control was 1% slower than in 0.1.93.
The MXF changes added 96–128 managed bytes per opening. The number
of bytes retained by the allocator at the end of opening was unchanged.

The AVI reader spent 1.60–2.56 times as long on full packet reads as
ManagedCodecs. Opening alone showed a larger gap. Mediana reads slice
headers to index the display times and restart points before returning
the reader. Packet traversal does not test the accuracy of these times.

## Time to the requested frame

Each measurement covers opening a seekable memory stream, seeking,
decoding to the first frame at or after the target and disposal. The
Mediana client calls `OpenVideoAsync`, `SeekAsync` and
`ReadFrameAtOrAfterAsync`. The other client calls `Demuxer.Open`,
`Seek`, `H264Decoder.Decode` and `Flush` as needed. Frame checks compare
all visible YUV bytes to FFmpeg 6.1.1 and the presentation time to the
expected display ordinal at the known fixed rate. Hashing runs separately.

All seven timed cases returned the reference image and timestamp in all
three builds. Each used twelve fresh processes per build with rotating
order, one warm-up and one timed operation per process. The table
reports medians. `capture` is OP1a with audio, `clip` is OP-Atom and
`shot` is AVI. Each group shares the same H.264 video without B pictures.
Requests at 3327 ms for 720p, 4785 ms for 540p and 5231 ms for Baseline
returned frames 84, 120 and 131 respectively, counting from zero.

| Source | Wall ms | CPU ms | Allocated bytes | Peak MiB | Reads | Bytes |
|---|---:|---:|---:|---:|---:|---:|
| capture-720.mxf | 20.41 / 20.85 / 23.30 | 20.42 / 20.82 / 23.30 | 3740192 / 3740304 / 7741880 | 27.09 / 27.19 / 34.31 | 483 / 339 / 4465 | 98228 / 92588 / 241870 |
| clip-720.mxf | 21.59 / 21.51 / 23.44 | 21.55 / 21.39 / 23.44 | 3718568 / 3718632 / 7694416 | 22.59 / 22.54 / 33.23 | 180 / 180 / 228 | 91123 / 91123 / 211008 |
| shot-720.avi | 20.87 / 21.38 / 65.60 | 20.83 / 21.38 / 65.63 | 3725376 / 3725376 / 10388832 | 22.60 / 22.57 / 36.17 | 89 / 89 / 363 | 225362 / 225362 / 179355 |
| capture-540.mxf | 19.77 / 20.21 / 22.59 | 19.77 / 20.21 / 22.59 | 2257552 / 2257664 / 5290368 | 25.33 / 25.31 / 30.68 | 644 / 452 / 5872 | 87199 / 79687 / 236810 |
| clip-540.mxf | 19.80 / 20.33 / 21.72 | 19.84 / 20.37 / 21.73 | 2235936 / 2236000 / 5241008 | 21.98 / 22.00 / 25.11 | 241 / 241 / 239 | 78094 / 78094 / 194779 |
| shot-540.avi | 19.92 / 19.79 / 21.62 | 19.92 / 19.77 / 21.60 | 2241968 / 2241968 / 5024888 | 21.98 / 22.00 / 24.61 | 81 / 81 / 471 | 179167 / 179167 / 60139 |
| baseline.mxf | 12.16 / 11.77 / 9.21 | 12.16 / 11.73 / 9.18 | 1047696 / 1047792 / 2130888 | 20.30 / 20.31 / 22.20 | 302 / 302 / 250 | 93060 / 93060 / 206461 |

Against 0.1.93, median frame times changed by less than 4% in either
direction. Against ManagedCodecs, Mediana used less wall time and CPU
on six of seven inputs. On Baseline, it took 28% more wall time.
Allocations and peak RSS were lower on all seven inputs. The AVI reader
made fewer calls but requested more bytes on both recorded inputs,
particularly at 540p.

## Correctness and reproduction

- Both Mediana builds and ManagedCodecs returned 7,626 packets and
  24,843,144 payload bytes across 19 MXF files. Every per-track SHA-256
  digest matched FFmpeg. Both Mediana builds agreed on first-track timestamps,
  durations and restart flags for 12 MXF and five AVI files.
- Mediana matched all 6,946 decoded pictures and 72 seeks against FFmpeg
  on nine MXF and three AVI inputs. Two additional 5472×3648 AVI files
  were used only for index and opening checks.
- A separate 11-target check included reordered pictures and both AVI
  packet layouts. Mediana matched all 11 targets. With the ManagedCodecs
  call sequence above, one target matched both checks, two returned
  matching pixels at a different timestamp and seven returned different
  pixels. The length-prefixed AVI raised `InvalidDataException`. Times
  from mismatched results were excluded.

See the [MXF input commands](indexed-body.md#reproduction) and
[AVC fixtures](avc-index.md#inputs). To repeat the three-container
comparison on a 25 fps OP1a recording with PCM audio, set `height` to
720 or 540 and use the corresponding recording as `input.mxf`.

```sh
ffmpeg -i input.mxf -map 0:v -map 0:a -c:a copy -c:v libx264 -pix_fmt yuv420p -threads 2 -g 25 -bf 0 -sc_threshold 0 -preset veryfast -f mxf "capture-$height.mxf"
ffmpeg -i "capture-$height.mxf" -map 0:v -c:v copy -f mxf_opatom "clip-$height.mxf"
ffmpeg -i "capture-$height.mxf" -map 0:v -c:v copy -f avi "shot-$height.avi"
dotnet test tests/Mediana.Tests -c Release --filter 'FullyQualifiedName~Mxf|FullyQualifiedName~H264EncodingSyntaxTests'
```
