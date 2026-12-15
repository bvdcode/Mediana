# Indexed packet delivery in AVI, MXF and Matroska

[Inputs and earlier AVI measurements](README.md) · [MXF inputs](../2026-12-15-mxf/README.md)

On nine H.264 AVI files the complete packet pass took 8–21% less time.
The MXF pass improved by 3–8% and the five Matroska cases by 2–6%.
These are in-memory demultiplexing results. The seven AVI video previews
changed by less than 2% in either direction.

## Method

The three-way tables show **Mediana 7abb55bb / Mediana b116553b /
ManagedCodecs 0.19.0**. The comparison uses ManagedCodecs.Containers
and ManagedCodecs.H264 from NuGet. Both Mediana revisions and the reference
ran as Release Native AOT executables on .NET 11 Linux x64, Core i5-12450H,
logical CPUs 6 and 7. Each process reads the same bytes in a seekable memory
stream. Mediana rents packet storage from the shared array pool. Managed
bytes are cumulative allocations per operation across threads. Peak RSS
includes the runtime, input and idle pooled buffers.

For opening and packet reading, each implementation ran six times in
rotating order. Each process ran eight warm-ups and seven batches of
120 operations, except the 48-frame AVI files (600), dense (16) and long
(6). Tables report medians of per-process medians. The full pass opens
a reader, visits all streams through EOF, accumulates sizes and durations
and disposes the packets and reader. The open-only pass includes disposal.
Verification, hashing, encoding the inputs and disk I/O were separate.

## Complete packet pass

| Input | Wall µs | CPU µs | Managed bytes | Peak MiB |
|---|---:|---:|---:|---:|
| shot-540.avi | 128.3 / 105.3 / 78.8 | 128.3 / 105.2 / 78.7 | 70266 / 63778 / 466328 | 25.14 / 25.32 / 24.32 |
| shot-720.avi | 113.0 / 88.8 / 76.2 | 112.9 / 88.8 / 76.1 | 55482 / 50594 / 605472 | 25.16 / 25.31 / 27.12 |
| lecture.avi | 114.3 / 95.9 / 76.5 | 114.0 / 95.9 / 76.3 | 55338 / 50538 / 648440 | 25.20 / 25.55 / 27.45 |
| long.avi | 3058.4 / 2732.8 / 1373.7 | 3052.0 / 2725.1 / 1373.6 | 1497886 / 1337086 / 2340904 | 28.48 / 28.93 / 29.73 |
| baseline.avi | 161.1 / 129.1 / 95.3 | 161.0 / 128.9 / 95.4 | 80925 / 72794 / 553256 | 25.02 / 25.43 / 26.55 |
| h264-avcc.avi | 31.2 / 28.7 / 13.6 | 31.2 / 28.7 / 13.5 | 21689 / 20153 / 13080 | 24.15 / 24.40 / 25.94 |
| h264-annexb.avi | 32.6 / 29.5 / 13.2 | 32.6 / 29.5 / 13.1 | 21505 / 19969 / 13168 | 24.05 / 24.49 / 25.95 |
| dense.avi | 342.2 / 288.0 / 542.8 | 341.2 / 288.2 / 541.5 | 95760 / 86072 / 5735840 | 30.43 / 30.56 / 31.34 |
| interleaved.avi | 259.0 / 210.1 / 324.2 | 258.3 / 209.9 / 323.5 | 131056 / 118125 / 2833768 | 27.84 / 27.98 / 28.34 |
| clip-540.mxf | 119.0 / 109.3 / 78.0 | 118.9 / 109.4 / 77.9 | 74343 / 67871 / 618696 | 25.09 / 25.24 / 24.97 |
| clip-720.mxf | 94.0 / 87.6 / 77.9 | 93.8 / 87.3 / 77.8 | 59543 / 54671 / 759536 | 25.12 / 25.58 / 26.18 |
| real.mxf | 179.7 / 173.9 / 211.0 | 179.2 / 173.7 / 210.8 | 108853 / 99269 / 1997880 | 26.98 / 27.27 / 27.64 |
| motion.mxf | 230.7 / 222.2 / 287.2 | 230.4 / 221.6 / 286.2 | 138728 / 125813 / 2752032 | 27.73 / 28.17 / 28.30 |

Mediana leads on the larger video packets in dense, on interleaved video
with PCM, and on the two OP1a MXF files with sound. It takes 1.17–2.23 times
as long on seven other AVI cases and 1.12–1.40 times as long on the two
video-only OP-Atom files. On interleaved, the PCM chunking differs (400
total packets in Mediana, 600 in ManagedCodecs). Audio payloads and track
durations match.

### More packet layouts

These columns show **Mediana aaff0b7a / Mediana b116553b**. Both revisions
include the compact AVI index. They isolate packet transfer for the
[Matroska](../../../../tests/Mediana.Tests/Data/Matroska)
and [MJPEG](../../../../tests/Mediana.Containers.Avi.Tests/Data/fixture.md)
fixtures. The reduction is 64 managed bytes per Matroska packet and 32
per AVI packet. AVI and MXF avoid an extra buffer lease, and Matroska also
avoids a separate lease for a slice of the published data.

| Input | Wall µs | CPU µs | Managed bytes | Peak MiB |
|---|---:|---:|---:|---:|
| movie-two-audio.mkv | 158.3 / 150.2 | 158.1 / 150.2 | 65498 / 56346 | 25.12 / 25.10 |
| mpeg2-pcm.mkv | 38.2 / 36.0 | 38.2 / 36.0 | 19904 / 18624 | 24.51 / 24.49 |
| aac-lace-ebml.mka | 12.5 / 12.2 | 12.4 / 12.2 | 9544 / 9352 | 24.38 / 24.41 |
| mp3-low-rate.mka | 89.2 / 85.5 | 89.2 / 85.5 | 43786 / 38538 | 24.89 / 24.76 |
| mp3-padding.mka | 19.8 / 19.4 | 19.8 / 19.4 | 12664 / 12280 | 24.40 / 24.47 |
| mjpeg-pcm.avi | 35.2 / 30.6 | 35.0 / 30.7 | 28530 / 25874 | 24.61 / 24.55 |
| mjpeg-mp3.avi | 40.8 / 36.4 | 40.8 / 36.4 | 30530 / 28098 | 24.67 / 24.70 |

## Opening and clocks

| Input | Wall µs | CPU µs | Managed bytes | Peak MiB |
|---|---:|---:|---:|---:|
| shot-540.avi | 71.4 / 62.1 / 7.6 | 71.5 / 62.0 / 7.7 | 11024 / 10936 / 8576 | 24.36 / 24.79 / 24.13 |
| shot-720.avi | 61.8 / 52.5 / 6.2 | 61.7 / 52.3 / 6.2 | 11040 / 10952 / 6928 | 24.52 / 24.87 / 23.80 |
| lecture.avi | 61.5 / 56.8 / 6.1 | 61.0 / 56.5 / 6.2 | 10896 / 10896 / 6928 | 24.53 / 24.88 / 23.77 |
| long.avi | 1802.1 / 1639.4 / 157.8 | 1799.2 / 1638.3 / 158.1 | 9632 / 9632 / 183736 | 20.60 / 20.73 / 25.55 |
| baseline.avi | 87.6 / 72.7 / 9.0 | 87.5 / 72.7 / 9.1 | 6840 / 6752 / 10168 | 23.86 / 24.07 / 24.45 |
| h264-avcc.avi | 19.8 / 18.1 / 2.5 | 19.8 / 18.1 / 2.4 | 7472 / 7472 / 3192 | 24.06 / 24.54 / 23.71 |
| h264-annexb.avi | 21.9 / 19.2 / 2.6 | 21.9 / 19.1 / 2.6 | 7288 / 7288 / 3128 | 23.99 / 24.51 / 25.66 |
| dense.avi | 101.5 / 85.1 / 10.9 | 101.3 / 85.0 / 11.0 | 6960 / 6872 / 12352 | 24.02 / 24.30 / 24.44 |
| interleaved.avi | 86.3 / 73.6 / 12.1 | 86.3 / 73.7 / 12.1 | 12528 / 12440 / 15632 | 26.71 / 26.88 / 28.49 |
| clip-540.mxf | 73.8 / 69.2 / 28.2 | 73.8 / 69.2 / 27.8 | 15056 / 14984 / 167800 | 24.41 / 24.95 / 24.43 |
| clip-720.mxf | 56.6 / 53.2 / 25.6 | 56.4 / 53.1 / 25.4 | 15056 / 14984 / 166248 | 24.55 / 25.03 / 24.52 |
| real.mxf | 81.3 / 81.2 / 60.2 | 81.2 / 81.2 / 60.4 | 19792 / 19808 / 206024 | 25.88 / 26.26 / 27.17 |
| motion.mxf | 101.8 / 104.5 / 70.9 | 101.6 / 104.5 / 70.9 | 19936 / 19952 / 207568 | 26.76 / 27.10 / 27.92 |

For AVI the two opening calls produce different timing information.
Mediana reads the first slice header of every video packet, computes
presentation order, checks the reference resets and validates random
access points. The [ManagedCodecs AVI demuxer](https://github.com/bisforboman/ManagedCodecs/blob/e3bdd6297e0865e8afda5e671d3b2cafcbd3e959/src/ManagedCodecs.Containers/Avi/AviDemuxer.cs#L414-L432)
assigns the packet's frame number to both PTS and DTS.

The 15 AVI inputs have one coded frame per video packet, a zero origin
and a constant frame interval. Invert the sequence of coded picture
numbers from a complete FFmpeg decode to get the presentation slot of
each packet. Compare it in frame ticks to the reader's PTS. The table
counts disagreements at the demuxer output, before decoder reordering.

```sh
ffprobe -v error -select_streams v:0 -show_entries frame=coded_picture_number -of json input.avi
```

| Input | Pictures | Mediana | ManagedCodecs |
|---|---:|---:|---:|
| baseline.avi | 250 | 0 | 0 |
| cartoons.avi | 500 | 0 | 480 |
| dense.avi | 300 | 0 | 0 |
| h264-annexb.avi | 48 | 0 | 40 |
| h264-avcc.avi | 48 | 0 | 40 |
| high10.avi | 200 | 0 | 189 |
| interleaved.avi | 200 | 0 | 0 |
| lecture-540.avi | 200 | 0 | 149 |
| lecture.avi | 150 | 0 | 140 |
| long.avi | 5025 | 0 | 4153 |
| mixed.avi | 400 | 0 | 370 |
| shot-540.avi | 200 | 0 | 0 |
| shot-720.avi | 150 | 0 | 0 |
| slides.avi | 375 | 0 | 0 |
| still.avi | 250 | 0 | 0 |
| Total | 8296 | 0 | 5561 |

Each AVI index entry now occupies 64 bytes, down from 96. For 256 entries
a page requests 16 KiB instead of 24 KiB. On this runtime the shared pool
previously rented a 32 KiB bucket, and now rents 16 KiB. With an exact-size
allocator the 5,025-picture index and reader scratch storage together
dropped from 484 to 324 KiB. A process-wide peak can still increase slightly
even when the reader holds less memory.

## Seeking to the same picture

The procedure and target timestamps are the same as in the
[previous seek comparison](README.md#indexed-frame-selection).
All 252 timed seeks used the same target frame numbers as the separate
byte-verified runs. These inputs have no B pictures. Both decoders returned
the expected timestamps and visible YUV bytes on the seven targets.

| Source | Wall ms | CPU ms | Allocated bytes | Peak MiB | Reads | Bytes |
|---|---:|---:|---:|---:|---:|---:|
| shot-720.avi | 20.40 / 20.38 / 62.68 | 20.42 / 20.39 / 62.49 | 3725408 / 3716808 / 10388832 | 22.63 / 22.55 / 36.20 | 82 / 82 / 363 | 225286 / 225286 / 179355 |
| shot-540.avi | 18.57 / 18.85 / 20.78 | 18.56 / 18.85 / 20.75 | 2242000 / 2233048 / 5024904 | 21.95 / 21.92 / 24.64 | 75 / 75 / 471 | 178087 / 178087 / 60139 |
| baseline.avi | 2.72 / 2.68 / 8.78 | 2.71 / 2.68 / 8.77 | 905752 / 897248 / 1908992 | 20.04 / 20.00 / 21.79 | 115 / 115 / 552 | 328837 / 328837 / 77458 |
| still.avi | 7.71 / 7.64 / 54.89 | 7.66 / 7.58 / 55.40 | 8086144 / 8077640 / 22139000 | 33.58 / 33.55 / 43.46 | 27 / 27 / 552 | 28683 / 28683 / 9270 |
| dense.avi | 6.11 / 6.14 / 33.64 | 6.09 / 6.10 / 33.61 | 2328528 / 2311832 / 6843472 | 28.27 / 28.22 / 35.29 | 323 / 323 / 602 | 163569 / 163569 / 630599 |
| slides.avi | 7.04 / 7.05 / 30.11 | 7.32 / 7.35 / 30.07 | 3779760 / 3763064 / 9846984 | 24.16 / 24.25 / 35.95 | 86 / 86 / 677 | 243611 / 243611 / 52352 |
| interleaved.avi | 11.01 / 11.22 / 34.91 | 11.00 / 11.18 / 34.89 | 2157856 / 2149352 / 7327104 | 24.97 / 24.89 / 32.52 | 230 / 230 / 1088 | 63485 / 63485 / 1624714 |

## Validation

- All 11,121 packets across 35 files delivered 29,596,163 bytes. Per-track
  SHA-256 hashes over the concatenated compressed payloads matched FFmpeg
  6.1.1 on all 35. The 15 H.264 AVI and four MXF inputs checked against
  ManagedCodecs also matched by track.
- The first track's 9,548 timestamps, durations and keyframe flags in
  17 AVI and ten MXF files matched the previous packet-transfer build.
  The compact index matched all 8,616 video entries in the original AVI
  comparison, including two 5472×3648 index-only inputs.
- All 9,346 pictures in the 15 H.264 AVI and six H.264 MXF inputs matched
  FFmpeg byte for byte in display order. Both grouped and separate reads
  were checked on AVI. All 216 indexed requests matched timestamps and
  visible samples, including backward and repeated targets.
- The MXF files clip-540 and clip-720 carry the same picture streams as
  shot-540 and shot-720. The OP1a files motion and real carry the video of
  lecture-540 and lecture respectively, with 48 kHz PCM.
