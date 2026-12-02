# Progressive deblocking in the H.264 pipeline

The SIMD path builds progressive edge strengths from packed grids of
prediction and coded-residual flags. It keeps the existing H.264 boundary
checks for motion and reference identities and applies the same pixel filters.

## Cold HLS requests

Three alternating fresh-process pairs use physical P cores 2 and 4. Each
writes a six-second fMP4 segment and initialization segment. Values are
**previous calculation / packed grid** medians.

| Output | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Package bytes |
| --- | ---: | ---: | ---: | ---: |
| 1280×720 | 1.27 / 1.26 | 2.23 / 2.23 | 88.12 / 88.25 | 1,560,625 |
| 960×540 | 1.13 / 1.06 | 1.72 / 1.73 | 75.62 / 75.62 | 1,024,932 |

Both builds produce byte-identical initialization and segment bytes.
Requests in order 2/0/1/2 reproduce individual fragments from the
ordered output. FFmpeg independently decodes both tracks in all eight
seek requests, verifying increasing DTS and stable presentation clocks.

[Commands and builds](metadata.json) · [Process timings](measurements.jsonl) ·
[Exact output checks](validation.jsonl) · [Independent seeks](seek-validation.jsonl)

## Sampled deblocking cost

A separate 5 ms CPU profile uses the same x86-64-v3 prototype for both
calculations and a 4,321-picture 720p24 chapter on physical E cores 10 and
11. Both transcoding modes reproduce the verified MPEG-TS hash.

| Operation | Progressive deblocking CPU (s) | Total process CPU (s) |
| --- | ---: | ---: |
| Decode all pictures | 3.020 / 2.365 | 34.805 / 34.630 |
| Fast CABAC transcode with B pictures | 3.190 / 2.315 | 106.520 / 105.210 |

[Sampled CPU by function](profiling.json)

## Complete 30-minute comparison

One timing pair uses a 43,201-picture 720p24 source and physical P
cores 0 and 6. The packed grid build ran first. Both builds use Fast
CABAC QP25, adaptive B luma and B-picture offset +5.

| Decoder deblocking | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Other pinned-core CPU (s) |
| --- | ---: | ---: | ---: | ---: |
| Previous calculation | 444.77 | 797.73 | 165.50 | 28.18 |
| Packed grids | 452.57 | 805.88 | 152.12 | 38.51 |

The complete 877,128,852-byte MPEG-TS files reproduce the same SHA-256
as the independently decoded High-profile sample. They preserve every
frame, increasing DTS and the measured presentation clocks in that
sample. A single timing pair measures full-pipeline resource use at
its observed background load.

[Complete timings and output identity](sustained.json) ·
[Independent High-profile validation](../2026-12-02-sustained-avc-high/README.md)
