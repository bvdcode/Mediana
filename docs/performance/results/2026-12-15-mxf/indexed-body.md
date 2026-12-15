# MXF OP1a indexed opening

[Reader contract](../../../mxf.md) · [AVC index measurements](avc-index.md) · [Input generation](../../../../tests/Mediana.Tests/Data/Mxf/README.md)

The reader follows linked body partitions, matches picture and sound
keys in the first edit unit and reads subsequent element headers at
indexed offsets. This skips system metadata and fill between elements.
The offset and constant-size rules follow [SMPTE ST 377-1](https://pub.smpte.org/pub/st377-1/),
2019 edition, sections 11.1.4 and 11.1.9.

Triple values throughout are Mediana `8d376303` / Mediana `6f797753` /
ManagedCodecs.Containers 0.19.0. The two readers do different work on
AVC. Mediana parses slice headers to establish presentation order and
IDR restart points. Zero temporal offsets in the container index can lead
to different timestamps between the readers even with identical payloads.

## Source reads during opening

A counting stream backed by a file records each read call and the bytes
returned to the library, including single-byte reads. Counts cover opening
and index construction. Stream buffering can combine calls into fewer
physical reads. The OP-Atom inputs exercise clip wrapping separately.

| Input | File bytes | Read calls | Bytes returned |
|---|---:|---:|---:|
| AVC 720p + PCM16 | 1992761 | 1216 / 472 / 4460 | 41240 / 26360 / 96823 |
| AVC 540p + PCM24 | 2756153 | 1616 / 622 / 5860 | 52170 / 32290 / 104923 |
| MPEG-2 + two PCM24 tracks | 4626489 | 1138 / 397 / 4913 | 29737 / 14917 / 572063 |
| AVC + PCM16, 25 pictures | 141369 | 216 / 97 / 960 | 11805 / 9425 / 76465 |
| AVC, three body partitions | 618577 | 3478 / 1193 / 11750 | 89251 / 43551 / 140896 |
| AVC, 19 body partitions | 5939987 | 30265 / 10269 / 101052 | 909738 / 509818 / 680143 |
| D-10, three pictures | 646189 | 33 / 24 / 327 | 4660 / 4480 / 72423 |
| D-10, 60 pictures | 12786733 | 432 / 138 / 1980 | 12640 / 6760 / 81030 |
| OP-Atom AVC 720p | 640569 | 169 / 169 / 216 | 19255 / 19255 / 73599 |
| OP-Atom AVC Baseline | 512569 | 269 / 269 / 216 | 27161 / 27161 / 75015 |

## Opening with a delayed source

Each asynchronous stream read waits for `Task.Delay(1, token)` before
reading the requested bytes. Times run from entering `OpenAsync` until it
returns a reader. The two Mediana builds alternated order on the same
machine. Values are medians of three runs, except for the 19-partition
input which ran once per build. Timer resolution and scheduling affect
these wall times. They model per-request latency on a seekable stream.

| Input | Before, ms | After, ms | Speedup |
|---|---:|---:|---:|
| AVC 720p + PCM16 | 1332.0 | 520.7 | 2.56× |
| AVC 540p + PCM24 | 1765.3 | 675.8 | 2.61× |
| MPEG-2 + two PCM24 tracks | 1241.0 | 434.3 | 2.86× |
| AVC + PCM16, 25 pictures | 235.4 | 109.3 | 2.15× |
| AVC, three body partitions | 3807.2 | 1301.9 | 2.92× |
| AVC, 19 body partitions | 32872.0 | 11189.0 | 2.94× |
| D-10, 60 pictures | 464.9 | 154.3 | 3.01× |

## In-memory performance

.NET SDK 11.0.100, Linux x64 Release Native AOT, Core i5-12450H,
logical CPUs 6 and 7. Each process used the same seekable in-memory
input and ran eight warm-ups, then seven batches. Each batch ran 120
iterations, except 400 on the 25-picture AVC and three-picture D-10 clips,
six on the 19-partition clip and 16 on the 60-picture D-10 clip. The
starting implementation rotated across six rounds. Each result is the
median of six process medians.

Wall time, process CPU time and managed allocation across all threads are
per iteration. Peak RSS covers the whole process, including input and
buffer pools. The Mediana reader used the shared array pool and returned
all packet leases. File reads, codec decoding and hashing were excluded
from these timings.

### Open, select all local audio tracks and dispose

| File | Wall µs | CPU µs | Allocated bytes | Peak MiB |
|---|---:|---:|---:|---:|
| AVC 720p + PCM16 | 121.8 / 88.5 / 67.0 | 121.8 / 88.6 / 67.0 | 18728 / 19680 / 206024 | 25.96 / 25.86 / 27.18 |
| AVC 540p + PCM24 | 159.5 / 114.8 / 81.5 | 159.6 / 114.8 / 81.5 | 18872 / 19824 / 207568 | 26.69 / 26.59 / 28.01 |
| MPEG-2 + two PCM24 tracks | 81.9 / 53.5 / 115.8 | 82.0 / 53.5 / 115.8 | 17992 / 18944 / 703888 | 28.27 / 28.38 / 32.16 |
| AVC + PCM16, 25 pictures | 33.0 / 28.3 / 28.8 | 33.1 / 28.3 / 28.8 | 18599 / 19551 / 133488 | 24.34 / 24.22 / 24.95 |
| AVC, three body partitions | 362.4 / 261.2 / 125.2 | 362.3 / 261.4 / 125.2 | 15400 / 17080 / 284296 | 24.69 / 24.63 / 24.65 |
| AVC, 19 body partitions | 3285.7 / 2355.3 / 1374.7 | 3286.8 / 2356.0 / 1411.1 | 24168 / 31672 / 1523120 | 25.38 / 25.68 / 46.53 |
| D-10, three pictures | 13.9 / 14.6 / 21.2 | 13.9 / 14.6 / 21.1 | 14287 / 15239 / 122136 | 24.66 / 24.71 / 25.32 |
| D-10, 60 pictures | 35.3 / 24.4 / 45.7 | 35.5 / 24.5 / 45.9 | 14248 / 15200 / 140664 | 31.49 / 31.62 / 36.95 |
| OP-Atom AVC 720p | 66.0 / 67.0 / 28.8 | 66.2 / 67.1 / 28.8 | 14776 / 14816 / 166248 | 24.52 / 24.44 / 24.61 |

### Open, select all local audio tracks, read through EOF and dispose

| File | Wall µs | CPU µs | Allocated bytes | Peak MiB |
|---|---:|---:|---:|---:|
| AVC 720p + PCM16 | 226.4 / 192.8 / 230.6 | 226.5 / 192.8 / 230.7 | 107789 / 108741 / 1997880 | 26.81 / 26.96 / 27.66 |
| AVC 540p + PCM24 | 302.5 / 252.8 / 318.4 | 302.6 / 252.8 / 318.3 | 137664 / 138616 / 2752032 | 27.82 / 27.80 / 28.32 |
| MPEG-2 + two PCM24 tracks | 267.9 / 229.2 / 562.2 | 267.9 / 229.2 / 562.2 | 129384 / 130336 / 5166200 | 28.54 / 28.59 / 30.37 |
| AVC + PCM16, 25 pictures | 45.5 / 41.0 / 40.0 | 45.5 / 41.0 / 40.0 | 33438 / 34390 / 242288 | 24.44 / 24.41 / 25.76 |
| AVC, three body partitions | 484.8 / 388.9 / 198.6 | 484.8 / 388.9 / 198.7 | 185949 / 187629 / 345432 | 26.03 / 25.93 / 24.59 |
| AVC, 19 body partitions | 4546.9 / 3594.5 / 2275.4 | 4549.1 / 3595.1 / 2305.3 | 1513317 / 1520821 / 3519032 | 32.02 / 31.96 / 47.81 |
| D-10, three pictures | 101.8 / 102.8 / 206.9 | 101.8 / 102.8 / 207.4 | 16399 / 17351 / 780359 | 24.90 / 24.79 / 23.59 |
| D-10, 60 pictures | 2097.6 / 2099.5 / 3120.6 | 2097.9 / 2099.7 / 3471.5 | 56488 / 57440 / 13293651 | 36.24 / 36.41 / 80.85 |
| OP-Atom AVC 720p | 107.8 / 109.0 / 85.3 | 107.8 / 109.0 / 85.3 | 59263 / 59303 / 802504 | 25.19 / 25.25 / 26.38 |

On the two recorded AVC inputs, Mediana's opening time fell by 27–28%.
Full reads took 15–16% less time than before and 16–21% less time than
ManagedCodecs. Opening alone still took 32–41% longer than ManagedCodecs.
On the two synthetic AVC inputs with multiple body partitions, full reads
took 1.58–1.96 times as long as ManagedCodecs. D-10 full read times
changed by at most 1%. The OP-Atom control still took 28% longer than
ManagedCodecs for a full read.

Tracking partitions and index mappings added 952 managed bytes on each
recorded OP1a input and 7,504 bytes on the 19-partition input. Across all
nine inputs, the largest increase in median peak RSS for a full read was
0.17 MiB. The new build allocated fewer managed bytes than ManagedCodecs
on all nine full reads.

## Verification

For 19 MXF files, both Mediana builds and ManagedCodecs agreed on packet
counts, total bytes and per-track payload hashes across 7,626 packets
(24,843,144 bytes). FFmpeg 6.1.1 matched all track hashes. On 12 MXF
and five AVI files the two Mediana builds produced identical first-track
presentation times, decode times, durations and keyframe flags. The
allocator reported the same outstanding bytes at the end of opening.
The delayed reads and timed in-memory runs verified zero outstanding
bytes after disposal.

All 6,946 H.264 pictures from nine MXF and three AVI inputs matched
FFmpeg byte for byte in display order. Six seeks per file verified the
last picture, midpoint, first and second pictures, two-thirds point
and repeated midpoint. Each result matched the requested timestamp
and reference pixels. The two 5472×3648 AVI inputs were checked only
for index values and opening I/O.

## Reproduction

The 720p, 540p, two-track MPEG-2 and OP-Atom inputs are described in
[the AVC measurements](avc-index.md#inputs). The 25-picture AVC and
three-partition inputs are `av.mxf` and `parts.mxf.gz` from the
[regression suite](../../../../tests/Mediana.Tests/Data/Mxf/README.md).
The following commands generate the 19-partition clip and both D-10
timing inputs with FFmpeg 6.1.1.

```sh
ffmpeg -f lavfi -i testsrc2=size=96x64:rate=25:duration=201 -map 0:v -threads 1 -g 25 -bf 2 -sc_threshold 0 -pix_fmt yuv420p -fflags +bitexact -flags:v +bitexact -c:v libx264 -f mxf long.mxf
for duration in 0.12 2.4
do
  ffmpeg -f lavfi -i testsrc2=size=720x576:rate=25:duration=$duration -f lavfi -i sine=frequency=777:sample_rate=48000:duration=$duration -c:v mpeg2video -g 1 -pix_fmt yuv422p -b:v 30000k -minrate 30000k -maxrate 30000k -bufsize 1200000 -rc_init_occupancy 1200000 -threads 2 -flags +ildct+low_delay -intra_vlc 1 -non_linear_quant 1 -qmax 28 -c:a pcm_s16le -ar 48000 -ac 2 -f mxf_d10 d10-$duration.mxf
done
dotnet test tests/Mediana.Tests -c Release --filter FullyQualifiedName~Mxf
```
