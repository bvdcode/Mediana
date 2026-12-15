# AVC index and packet reading

[MXF](../../../mxf.md) and [AVI](../../../avi.md) share H.264 slice
parsing and presentation ordering. A probe starts with up to 64 bytes
and extends the window when the NAL framing or slice header needs more
data. Indexing checks the same syntax as decoding, including reference
list changes, prediction weights and memory management operations. It
keeps only timing, restart and parameter set information.

## Input reads during opening

A counting stream over a file recorded the number of calls and bytes
returned to the reader. The call counts stayed constant. File sizes
include metadata and padding.

| File | File bytes | Reads | Bytes before | Bytes after |
|---|---:|---:|---:|---:|
| MXF OP1a, 720p + PCM16 | 1992761 | 1216 | 259531 | 41240 |
| MXF OP-Atom, 720p | 640569 | 169 | 237546 | 19255 |
| MXF OP-Atom, 96×64 | 18489 | 44 | 14650 | 7320 |
| MXF OP1a, 540p + PCM24 | 2756153 | 1616 | 157752 | 52170 |
| MXF OP-Atom, Baseline | 512569 | 269 | 494069 | 27161 |
| MXF OP-Atom, High 10 | 374329 | 319 | 365335 | 31111 |
| AVI, Annex B | 13100 | 25 | 6971 | 6971 |
| AVI, length prefixes | 12992 | 25 | 6901 | 6901 |
| AVI, 720p | 641144 | 70 | 115064 | 115064 |
| AVI, 5472×3648, 275 pictures | 2104458076 | 310 | 28800 | 28800 |
| AVI, 5472×3648, 45 pictures | 446946612 | 67 | 8348 | 8348 |

AVI already batches nearby chunk headers. Network latency and physical
disk traffic are outside this measurement.

## Timing

Values are Mediana at `2eeda51b` / Mediana at `2d0bd3f7` / ManagedCodecs.Containers
0.19.0. Each build uses .NET SDK 11.0.100 Release Native AOT on Linux x64
with affinity to logical CPUs 6 and 7 of a Core i5-12450H. Both libraries
use a seekable memory stream over identical input. Mediana uses a shared
array pool and releases each returned packet.

Each variant ran in a separate process with eight warm-up iterations
and seven batches of 120 iterations, or 600 for the 96×64 clip and the
two short AVI fixtures. Results are medians of six process medians
with the starting variant rotated each round. Wall and CPU time and
all-thread allocated bytes are per iteration. Peak RSS covers the entire
process, including the input and pooled buffers. Decoding, hashing,
fixture generation and disk reads are outside these timings.

### Opening and disposing the reader

Mediana constructs a seekable presentation index and checks IDR access
points. ManagedCodecs defers AVI packet reads and uses the MXF index for
picture timestamps. In the two original AVC samples with B pictures,
zero temporal offsets in that index make the timestamp assignments
differ between readers.

| File | Wall µs | CPU µs | Allocated bytes | Peak MiB |
|---|---:|---:|---:|---:|
| MXF OP1a, 720p + PCM16 | 201.2 / 140.6 / 75.4 | 200.4 / 140.6 / 75.5 | 107845 / 18728 / 206024 | 26.70 / 25.96 / 27.10 |
| MXF OP-Atom, 720p | 99.0 / 68.7 / 29.6 | 99.1 / 68.7 / 29.6 | 103806 / 14776 / 166248 | 25.21 / 24.45 / 24.59 |
| MXF OP-Atom, 96×64 | 28.7 / 20.8 / 20.1 | 28.7 / 20.8 / 20.1 | 33372 / 14641 / 116864 | 24.24 / 24.13 / 23.91 |
| MXF OP1a, 540p + PCM24 | 201.1 / 167.9 / 86.8 | 201.2 / 168.0 / 86.8 | 110989 / 18872 / 207568 | 27.39 / 26.77 / 27.88 |
| MXF OP-Atom, Baseline | 125.3 / 92.7 / 35.0 | 125.3 / 92.7 / 35.1 | 91382 / 14480 / 169048 | 25.00 / 24.43 / 24.50 |
| MXF OP-Atom, High 10 | 173.2 / 122.9 / 38.2 | 173.3 / 122.9 / 38.3 | 158822 / 14744 / 222040 | 25.41 / 24.21 / 24.32 |
| AVI, Annex B | 36.7 / 26.9 / 3.0 | 36.7 / 26.9 / 3.0 | 44346 / 7368 / 3128 | 24.33 / 23.96 / 25.66 |
| AVI, length prefixes | 28.4 / 24.1 / 2.7 | 28.4 / 24.1 / 2.6 | 28969 / 7440 / 3192 | 24.09 / 24.02 / 23.77 |
| AVI, 720p | 99.0 / 75.8 / 6.4 | 99.1 / 75.9 / 6.4 | 99797 / 10864 / 6928 | 25.31 / 24.66 / 23.79 |

### Opening, reading every track to EOF and disposing the reader

| File | Wall µs | CPU µs | Allocated bytes | Peak MiB |
|---|---:|---:|---:|---:|
| MXF OP1a, 720p + PCM16 | 273.8 / 238.5 / 250.0 | 273.9 / 238.5 / 250.0 | 196907 / 107789 / 1997880 | 27.66 / 26.95 / 27.64 |
| MXF OP-Atom, 720p | 147.2 / 111.7 / 96.8 | 147.2 / 111.7 / 96.8 | 148294 / 59263 / 802504 | 25.94 / 25.18 / 26.30 |
| MXF OP-Atom, 96×64 | 34.0 / 27.1 / 22.8 | 34.0 / 27.1 / 22.9 | 40789 / 22058 / 129064 | 24.30 / 24.27 / 23.91 |
| MXF OP1a, 540p + PCM24 | 358.5 / 323.9 / 333.1 | 358.6 / 323.9 / 333.1 | 229651 / 137664 / 2752032 | 28.41 / 27.74 / 28.28 |
| MXF OP-Atom, Baseline | 186.8 / 153.8 / 103.0 | 186.8 / 153.9 / 103.1 | 165470 / 88654 / 678272 | 25.70 / 25.09 / 25.46 |
| MXF OP-Atom, High 10 | 240.9 / 192.4 / 107.1 | 240.9 / 192.4 / 107.0 | 247797 / 103718 / 593408 | 26.17 / 24.99 / 24.60 |
| AVI, Annex B | 49.0 / 39.9 / 15.4 | 49.0 / 39.9 / 15.3 | 58571 / 21585 / 13168 | 24.46 / 24.20 / 25.95 |
| AVI, length prefixes | 40.9 / 37.8 / 15.4 | 40.9 / 37.8 / 15.4 | 43186 / 21657 / 13080 | 24.35 / 24.17 / 25.96 |
| AVI, 720p | 165.3 / 132.7 / 95.2 | 165.4 / 132.8 / 95.2 | 144240 / 55306 / 648440 | 25.86 / 25.23 / 27.37 |
| MXF OP1a, MPEG-2 + two PCM24 tracks | 295.2 / 283.1 / 653.1 | 295.3 / 283.2 / 653.1 | 129384 / 129384 / 5166200 | 28.56 / 28.66 / 30.31 |

Across the nine AVC inputs, opening time fell by 15–31% and allocation
volume at open by 56–91%. End-to-end packet reading time fell by 8–24%.
The MPEG-2 control also varied by 4% on the full pass. The 3–5% margins
against ManagedCodecs on the two OP1a AVC clips are small enough to
warrant a repeat on an idle machine. Mediana took 1.15–1.80 times as
long on the OP-Atom clips and 1.39–2.59 times as long on AVI.

## Verification

Track hashes, packet counts and payload sizes matched ManagedCodecs on
16 MXF and three AVI files, covering 2152 packets. FFmpeg 6.1.1 stream
hashes matched on every track. All 1346 decoded AVC pictures in seven
MXF and three AVI inputs matched FFmpeg byte for byte in display order.
Six indexed seeks per file returned the expected pixels and timestamps,
including backwards and repeated targets.

The separate AVI timing change in `0156714c` shifts decode timestamps by
one tick in the three reordered AVI inputs. Presentation times, durations
and keyframe flags stayed identical. The two 5472×3648 AVI inputs were
checked for opening I/O and index values only.

## Inputs

The [AVI fixtures](../../../../tests/Mediana.Containers.Avi.Tests/Data/h264-fixture.md)
use closed GOPs with B pictures. The 720p inputs in both containers carry
the same 150 pictures from one recorded scene. The 540p recording uses
200 pictures with three slices each, weighted prediction and up to three
B pictures. The MPEG-2 control uses 125 pictures and two audio tracks.
The synthetic MXF inputs can be produced with FFmpeg 6.1.1.

```sh
ffmpeg -f lavfi -i testsrc2=size=96x64:rate=25:duration=1 -map 0:v -threads 1 -g 10 -bf 2 -sc_threshold 0 -pix_fmt yuv420p -fflags +bitexact -flags:v +bitexact -c:v libx264 -f mxf_opatom atom.mxf
ffmpeg -f lavfi -i testsrc2=size=352x288:rate=25:duration=10 -c:v libx264 -profile:v baseline -g 50 -threads 1 -f mxf_opatom baseline.mxf
ffmpeg -f lavfi -i testsrc2=size=320x180:rate=25:duration=12 -c:v libx264 -g 72 -threads 1 -vf format=yuv420p10le -profile:v high10 -pix_fmt yuv420p10le -f mxf_opatom ten.mxf
```
