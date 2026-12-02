# Adaptive B-picture transform at B offset +5 in cold HLS

Three alternating fresh-process pairs use the same AVC/AAC input and
Native AOT benchmark executable on physical P cores 2 and 4.
Each timed request writes the first six-second fMP4 segment and its
initialization segment. Both modes use QP25, B-picture QP offset +5,
temporal quantization and the same audio settings. Values are
**Main 4×4 B luma / High adaptive B luma** medians.

| Output | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Package bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1280×720 | 1.48 / 1.44 | 2.82 / 2.43 | 115.38 / 115.12 | 2,635,521 / 2,607,512 | 45.990918 / 45.985510 | 0.989733 / 0.989711 |
| 960×540 | 1.08 / 1.14 | 1.92 / 2.10 | 91.00 / 90.75 | 1,724,247 / 1,709,691 | 44.815922 / 44.814411 | 0.987346 / 0.987334 |

Independent decoding verifies both tracks of all three segments in both
modes for each size. Video and AAC packet clocks and AAC payloads match.
Repeated adaptive requests in the order 2/0/1/2 match their corresponding
all-segment outputs and decode independently. The default B offset and
explicit +4 produce the same package. A signed −1 changes the video package.

[Configuration](metadata.json) · [All timings](measurements.jsonl) ·
[Decoded quality](segment-validation.jsonl) · [Timed output checks](validation.jsonl) ·
[Seek validation](seek-validation.jsonl) ·
[Signed option check](offset-validation.json)
