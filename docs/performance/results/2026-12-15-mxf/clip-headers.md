# H.264 header reads in OP-Atom clips

[MXF reader](../../../mxf.md) · [AVI packet delivery](../2026-12-15-avi/packet-delivery.md)

The default reader transferred 12–46% fewer bytes while opening four
OP-Atom clips. The request count stayed the same. On a stream with a
1 ms delay per read, grouping nearby headers reduced elapsed time by
57–90%. Grouping can transfer most of a tightly packed file. For example,
the 55-second clip required 61,255 bytes in the default mode and 447,822
with grouping out of 532,537 bytes in the file.

## Opening a delayed source

Each cell lists **Mediana faab1d3a / Mediana 08951e99 default /
Mediana 08951e99 grouped / ManagedCodecs.Containers 0.19.0**.
Grouping uses `new MxfReaderFactory(new MxfReadOptions { CoalesceAvcHeaders = true })`.
The two recordings contain 200 and 150 pictures without B-frames.
The generated clips contain 75 and 1,375 pictures with B-frames.

| Input | Reads | Bytes | Wall ms |
|---|---:|---:|---:|
| small.mxf | 94 / 94 / 20 / 217 | 8,095 / 7,143 / 10,523 / 21,232 | 104.5 / 103.4 / 22.8 / 231.9 |
| packed.mxf | 1,394 / 1,394 / 133 / 216 | 114,055 / 61,255 / 447,822 / 91,866 | 1,551.8 / 1,549.0 / 148.0 / 236.0 |
| clip-540.mxf | 219 / 219 / 53 / 216 | 23,211 / 15,531 / 124,740 / 74,349 | 240.9 / 240.8 / 59.7 / 232.4 |
| clip-720.mxf | 169 / 169 / 72 / 216 | 19,261 / 13,501 / 154,915 / 73,599 | 186.2 / 186.8 / 79.7 / 231.1 |

Each sample opens one reader over a seekable file in a fresh process.
The wrapper delays every synchronous read, including single-byte reads,
with `Thread.Sleep(1)` and every asynchronous read with `Task.Delay(1)`.
The timer ends on return from the reader constructor or `OpenAsync`.
Values are medians of four runs with rotating order. Scheduling overhead
is included. Seek calls have no artificial delay and transfer bandwidth
is unrestricted. The two Mediana modes retained the same allocator
balance at open (48 KiB for packed and 8 KiB for each shorter clip)
and zero bytes after disposal.

## In-memory OP-Atom

The four columns within each cell follow the same order. ManagedCodecs
opens and completes a packet pass faster on all four in-memory inputs.
Mediana allocates fewer managed bytes on these inputs, with comparable
peak working sets. The full packet pass includes opening, visiting all
streams until EOF, counting bytes and duration, and disposal.

### Opening

| Input | Wall µs | CPU µs | Managed bytes | Peak MiB |
|---|---:|---:|---:|---:|
| small.mxf | 37.5 / 36.7 / 33.2 / 20.1 | 37.5 / 36.5 / 33.0 / 20.1 | 14776 / 14832 / 14832 / 137976 | 24.31 / 24.32 / 24.34 / 24.13 |
| packed.mxf | 479.4 / 461.8 / 402.8 / 127.8 | 479.6 / 461.8 / 402.9 / 127.7 | 15424 / 15480 / 15480 / 562640 | 25.00 / 25.00 / 25.02 / 26.70 |
| clip-540.mxf | 67.4 / 64.8 / 59.5 / 28.0 | 67.5 / 64.8 / 59.5 / 27.6 | 14984 / 15040 / 15040 / 167800 | 24.71 / 24.73 / 24.86 / 24.70 |
| clip-720.mxf | 54.5 / 52.4 / 51.2 / 25.6 | 54.4 / 52.4 / 51.2 / 25.4 | 14984 / 15040 / 15040 / 166248 | 24.96 / 24.86 / 24.91 / 24.71 |

### Complete packet pass

| Input | Wall µs | CPU µs | Managed bytes | Peak MiB |
|---|---:|---:|---:|---:|
| small.mxf | 52.6 / 51.1 / 46.6 / 29.1 | 52.7 / 51.0 / 46.6 / 29.0 | 34663 / 34719 / 34719 / 146776 | 24.71 / 24.64 / 24.63 / 24.33 |
| packed.mxf | 746.7 / 733.0 / 681.1 / 329.9 | 746.6 / 733.0 / 681.2 / 329.9 | 379036 / 379092 / 379092 / 1106336 | 27.99 / 27.85 / 28.05 / 28.60 |
| clip-540.mxf | 110.5 / 108.2 / 102.5 / 80.0 | 110.5 / 108.3 / 102.5 / 80.0 | 67871 / 67927 / 67927 / 618696 | 25.45 / 25.41 / 25.41 / 25.30 |
| clip-720.mxf | 89.8 / 87.5 / 87.5 / 82.5 | 89.8 / 87.5 / 87.5 / 82.3 | 54671 / 54727 / 54727 / 759536 | 25.54 / 25.59 / 25.52 / 26.46 |

## In-memory AVI and OP1a

Each cell lists **Mediana faab1d3a / Mediana 08951e99 default /
ManagedCodecs.Containers 0.19.0**. The updated H.264 reader resolves a
single picture parameter set and its sequence once per configuration
and classifies field pictures without computing the macroblock layout.
Opening the nine AVI inputs took 5–8% less time than before. On the dense
AVI the complete pass changed by less than 1%. Mediana led the complete
pass on dense and interleaved AVI and both OP1a recordings. ManagedCodecs
led the other seven cases.

### Opening

| Input | Wall µs | CPU µs | Managed bytes | Peak MiB |
|---|---:|---:|---:|---:|
| shot-540.avi | 61.2 / 57.4 / 7.8 | 61.1 / 57.4 / 7.8 | 10936 / 11032 / 8576 | 24.79 / 24.74 / 24.48 |
| shot-720.avi | 52.4 / 49.3 / 6.2 | 52.3 / 49.3 / 6.2 | 10952 / 11048 / 6928 | 24.91 / 24.91 / 24.05 |
| lecture.avi | 56.6 / 52.9 / 6.2 | 56.6 / 52.9 / 6.2 | 10896 / 10992 / 6928 | 24.89 / 24.94 / 24.02 |
| long.avi | 1685.5 / 1579.4 / 161.8 | 1686.1 / 1579.8 / 162.1 | 9632 / 9680 / 183736 | 20.82 / 20.79 / 25.92 |
| baseline.avi | 73.5 / 68.8 / 9.1 | 73.5 / 68.9 / 9.1 | 6752 / 6800 / 10168 | 24.12 / 24.18 / 24.67 |
| h264-avcc.avi | 17.9 / 17.0 / 2.5 | 17.9 / 17.0 / 2.5 | 7472 / 7520 / 3192 | 24.41 / 24.35 / 23.92 |
| h264-annexb.avi | 19.5 / 18.1 / 2.4 | 19.5 / 18.1 / 2.4 | 7288 / 7336 / 3128 | 24.46 / 24.38 / 25.98 |
| dense.avi | 87.1 / 80.4 / 10.9 | 86.3 / 80.5 / 11.1 | 6872 / 6920 / 12352 | 24.24 / 24.35 / 24.61 |
| interleaved.avi | 73.8 / 68.9 / 12.8 | 73.8 / 68.9 / 12.6 | 12440 / 12536 / 15632 | 27.00 / 26.98 / 28.76 |
| motion.mxf | 103.6 / 100.1 / 73.3 | 103.7 / 100.1 / 73.3 | 19952 / 20008 / 207568 | 26.95 / 27.15 / 28.25 |
| real.mxf | 81.3 / 78.0 / 60.5 | 81.3 / 78.0 / 60.4 | 19808 / 19864 / 206024 | 26.18 / 26.29 / 27.38 |

### Complete packet pass

| Input | Wall µs | CPU µs | Managed bytes | Peak MiB |
|---|---:|---:|---:|---:|
| shot-540.avi | 113.0 / 103.3 / 76.3 | 112.7 / 103.4 / 76.3 | 63778 / 63874 / 466328 | 25.28 / 25.30 / 24.45 |
| shot-720.avi | 88.8 / 87.8 / 76.8 | 88.9 / 88.0 / 76.8 | 50594 / 50690 / 605472 | 25.42 / 25.45 / 27.44 |
| lecture.avi | 95.0 / 93.5 / 75.2 | 95.1 / 93.6 / 75.2 | 50538 / 50634 / 648440 | 25.57 / 25.69 / 27.63 |
| long.avi | 2803.3 / 2575.6 / 1371.7 | 2804.1 / 2576.2 / 1372.3 | 1337086 / 1337134 / 2340904 | 28.73 / 28.79 / 29.99 |
| baseline.avi | 131.6 / 126.3 / 92.1 | 131.7 / 126.3 / 92.2 | 72794 / 72842 / 553256 | 25.50 / 25.45 / 26.94 |
| h264-avcc.avi | 27.5 / 27.1 / 13.2 | 27.6 / 27.1 / 13.2 | 20153 / 20201 / 13080 | 24.34 / 24.48 / 26.18 |
| h264-annexb.avi | 29.1 / 28.8 / 12.9 | 29.1 / 28.8 / 12.9 | 19969 / 20017 / 13168 | 24.37 / 24.62 / 26.33 |
| dense.avi | 289.6 / 290.9 / 545.6 | 289.8 / 291.0 / 545.9 | 86072 / 86120 / 5735840 | 30.56 / 30.52 / 31.66 |
| interleaved.avi | 211.4 / 208.8 / 315.8 | 211.4 / 208.8 / 315.4 | 118125 / 118221 / 2833768 | 28.11 / 27.96 / 28.68 |
| motion.mxf | 224.8 / 221.8 / 290.0 | 224.6 / 221.9 / 290.0 | 125813 / 125869 / 2752032 | 28.20 / 28.20 / 28.57 |
| real.mxf | 175.7 / 174.2 / 209.2 | 175.8 / 174.3 / 209.2 | 99269 / 99325 / 1997880 | 27.38 / 27.30 / 27.94 |

## Timing and validation

All timing runs used .NET SDK 11.0.100, Linux x64 Release Native AOT
on a Core i5-12450H, restricted to logical CPUs 2 and 6 on distinct
physical cores. In-memory runs used a seekable memory stream with no
delay. Each variant ran six times in rotating order with eight warm-ups
and seven batches per process. Each batch contained 120 operations,
except for the 48-picture inputs (600), dense (16) and long (6).
Results are medians of process medians. CPU is process CPU time.
Managed bytes are the change in `GC.GetTotalAllocatedBytes(true)` per
operation. Peak working set includes the runtime, input and pooled
buffers. Mediana used the shared array pool. The open-only measurements
in memory include disposal.

Verification ran separately from timing.

- Per-track SHA-256 values agreed between both Mediana versions,
  ManagedCodecs and FFmpeg for 11,696 packets (25,205,352 bytes) from
  15 AVI and eight MXF files. Packet boundaries can differ for PCM.
- For one picture per packet with constant edit rate, inverting FFprobe's
  `coded_picture_number` sequence gives the expected presentation slot in
  frame ticks. All 8,296 AVI and 2,500 MXF slots matched in Mediana.
  ManagedCodecs returned a different slot for 5,561 AVI and 1,511 MXF
  pictures. The cost of deriving presentation order is included in
  Mediana's opening time. Demultiplexing times alone do not measure
  the cost of reaching the same displayed picture.
- Full Mediana decodes matched the raw FFmpeg planes and zero-origin
  frame clocks on all 23 files. Both sparse and grouped modes were checked
  on AVI and clip-wrapped MXF, plus one pass on each of four OP1a files.
  All 20,892 decoded pictures across the 42 passes matched. Six seeks per
  pass checked the last, middle, first, second, two-thirds and middle
  pictures again, for 252 matches including timestamps.

## Reproduction

Use [the recording and remux commands](avc-opening.md) and
[the AVI fixtures](../2026-12-15-avi/README.md#validation-and-inputs).
The small clip is also [a compressed regression input](../../../../tests/Mediana.Tests/Data/Mxf/avc-atom.mxf.gz).

```sh
ffmpeg -f lavfi -i testsrc=size=64x48:rate=25:duration=3 -map 0:v -threads 1 -g 25 -bf 2 -sc_threshold 0 -pix_fmt yuv420p -fflags +bitexact -flags:v +bitexact -c:v libx264 -f mxf_opatom small.mxf
ffmpeg -f lavfi -i testsrc2=size=96x64:rate=25:duration=55 -map 0:v -threads 1 -g 25 -bf 2 -sc_threshold 0 -pix_fmt yuv420p -fflags +bitexact -flags:v +bitexact -c:v libx264 -f mxf_opatom packed.mxf
ffprobe -v error -select_streams v:0 -show_entries frame=coded_picture_number -of json packed.mxf
ffmpeg -v error -i packed.mxf -map 0 -c copy -f streamhash -hash sha256 -
dotnet test tests/Mediana.Tests -c Release --filter 'FullyQualifiedName~MxfTests|FullyQualifiedName~H264ConfigurationTests'
dotnet test tests/Mediana.Containers.Avi.Tests -c Release
```
