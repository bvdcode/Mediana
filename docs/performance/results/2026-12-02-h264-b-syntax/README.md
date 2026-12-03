# HLS without reconstructing non-reference H.264 B pictures

December 2, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · .NET 11
Native AOT (x86-64-v3). Both builds use Fast CABAC at base QP27 with
non-reference B pictures and the same AVC input decoder. The candidate
emits the same syntax and omits the B-picture pixel writes and inverse
transforms.

The 18-second input retains the original AVC packets and uses stereo
48 kHz AAC prepared before timing. Each fresh process writes the initial
six-second fMP4 fragment on E cores 8 and 9. The table shows medians from
three rotated control / candidate pairs.

| Output | Elapsed s | CPU s | Peak RSS MiB | Initialization and first fragment bytes |
| --- | ---: | ---: | ---: | ---: |
| 1280×720 | 1.60 / 1.47 | 2.91 / 2.65 | 92.00 / 92.25 | 1,560,625 |
| 960×540 | 1.25 / 1.27 | 2.31 / 2.34 | 77.62 / 77.88 | 1,024,932 |

All timed outputs match byte for byte. Requests 2, 0, 1 and 2 reproduce
the corresponding fragments from the ordered run. FFmpeg independently
decodes the video and AAC on every request with strictly increasing DTS
in each track. Each fragment contains 144 video frames and 281 or 283
AAC packets.

## B-picture workspace allocation

Both builds omit disposable B-picture reconstruction. The candidate
allocates syntax data and omits the unused pixel surface. Three further
rotated pairs per size use the same HLS settings on E cores 8 and 9.
The control / candidate medians are below.

| Output | Elapsed s | CPU s | Peak RSS MiB |
| --- | ---: | ---: | ---: |
| 1280×720 | 1.51 / 1.53 | 2.76 / 2.79 | 92.38 / 88.38 |
| 960×540 | 1.20 / 1.21 | 2.26 / 2.26 | 77.88 / 75.50 |

The initialization and media bytes match each prior rendition. The
2, 0, 1 and 2 requests also match the prior fingerprints and independently
decode both tracks with the same video and audio clocks.

## Complete transcodes

The full-process Fast CABAC encode uses base QP25 on E cores 8 and 9.
Three rotated process pairs reproduce the same MPEG-TS fingerprints in
both builds. The High-profile checks with adaptive B transforms use one
pair each, with independent FFmpeg decoding in every run.

| Source | Elapsed s | CPU s | Peak RSS MiB |
| --- | ---: | ---: | ---: |
| Recorded film, 865 pictures | 8.83 / 8.63 | 16.41 / 16.39 | 129.50 / 129.25 |
| Recorded scene join, 913 pictures | 9.11 / 9.12 | 17.58 / 17.59 | 134.00 / 122.62 |
| Portrait recording, 180 pictures | 7.38 / 7.20 | 12.77 / 12.36 | 156.38 / 151.25 |
| Synthetic motion, 432 pictures | 8.20 / 7.63 | 14.68 / 13.98 | 240.12 / 238.12 |
| Continuous 180-second chapter, 4,321 pictures | 55.19 / 51.72 | 106.71 / 100.77 | 142.00 / 141.12 |
| Recorded film, High profile | 8.85 / 8.77 | 17.00 / 16.77 | 131.25 / 124.88 |
| Portrait recording, High profile | 7.37 / 7.42 | 12.80 / 12.59 | 158.25 / 175.50 |

The following control pairs disable B pictures and continue to reconstruct
all coded samples. These runs use E cores 10 and 11. The complete output
is byte-identical within each pair.

| Source | Elapsed s | CPU s | Peak RSS MiB |
| --- | ---: | ---: | ---: |
| Recorded film, 865 pictures | 10.03 / 10.12 | 18.92 / 18.76 | 130.50 / 130.62 |
| Synthetic motion, 432 pictures | 8.02 / 8.10 | 15.00 / 15.06 | 234.75 / 229.75 |

[Complete transcode timings](excerpts.jsonl) · [Anchor-only timings](anchor-only.jsonl)

[Timings](measurements.jsonl) · [Output checks](validation.jsonl) ·
[Seek and repeat checks](seek-validation.jsonl) · [Build and workload settings](metadata.json)
