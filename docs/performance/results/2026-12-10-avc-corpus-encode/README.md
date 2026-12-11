# Raw H.264 encoding on Xiph and UVG

[Encoding workloads](../../video-encoding.md) · [H.264 reports](../../reports-avc.md) ·
[AV1 encoder references on the same source clips](../2026-12-10-av1-encode-reference/README.md)

Five alternating fresh-process pairs run on logical CPUs 0 and 6 of an
Intel Core i5-12450H. Mediana `464d857c` uses Linux x64 .NET 11 Native AOT
and pooled media buffers. FFmpeg 6.1.1 runs libx264 `veryfast`, CRF 25,
with two encoder threads, closed GOPs and scene cuts disabled. Both timed
operations read raw progressive 8-bit 4:2:0 Y4M and write video-only MPEG-TS.
The Main runs use I/P pictures. The High runs allow a single non-reference
B picture between anchors, and Mediana uses its temporal quantizer and
adaptive B-picture transforms.

Each reference setting stays fixed while calibration selects the closest
Mediana PSNR point and closest H.264 packet size from the tested integer
QPs. A shared point appears once. PSNR target labels indicate the closest
measured PSNR, with SSIM alongside it. Size target labels refer to
compressed video packets as parsed by ffprobe. Transport size is also
recorded for each run.

## Paired measurements

| Source / profile / target | Mediana QP | CPU s, x264 / Mediana | Elapsed s, x264 / Mediana | Peak RSS MB, x264 / Mediana | Payload bytes, x264 / Mediana | TS bytes, x264 / Mediana | PSNR dB, x264 / Mediana | SSIM, x264 / Mediana |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Foreman / Main / PSNR | 33 | 0.379 / 0.675 | 0.245 / 0.658 | 63.3 / 16.0 | 468,360 / 528,178 | 554,976 / 613,632 | 36.021 / 35.817 | 0.939383 / 0.930857 |
| Foreman / Main / size | 34 | 0.378 / 0.598 | 0.246 / 0.577 | 63.2 / 16.1 | 468,360 / 463,826 | 554,976 / 546,140 | 36.021 / 35.293 | 0.939383 / 0.925237 |
| Ducks Take Off / Main / PSNR | 36 | 1.377 / 1.993 | 0.835 / 1.981 | 119.7 / 28.7 | 2,838,406 / 2,653,200 | 2,920,392 / 2,731,640 | 31.888 / 31.912 | 0.884596 / 0.890978 |
| Bosphorus / Main / PSNR | 32 | 2.422 / 4.080 | 1.560 / 4.093 | 201.2 / 43.9 | 2,188,384 / 2,478,845 | 2,265,964 / 2,561,688 | 40.141 / 40.315 | 0.954380 / 0.952338 |
| Bosphorus / Main / size | 33 | 2.477 / 4.072 | 1.539 / 4.057 | 203.4 / 43.9 | 2,188,384 / 2,250,818 | 2,265,964 / 2,329,884 | 40.141 / 39.904 | 0.954380 / 0.948703 |
| Foreman / High / PSNR | 34 | 0.404 / 0.469 | 0.261 / 0.460 | 65.3 / 19.1 | 406,839 / 611,857 | 490,868 / 698,984 | 36.000 / 35.940 | 0.941518 / 0.934550 |
| Foreman / High / size | 37 | 0.442 / 0.441 | 0.292 / 0.438 | 65.3 / 19.0 | 406,839 / 415,333 | 490,868 / 497,824 | 36.000 / 34.542 | 0.941518 / 0.916834 |
| Ducks Take Off / High / PSNR | 38 | 1.336 / 1.543 | 0.846 / 1.576 | 126.9 / 40.0 | 2,314,599 / 2,585,405 | 2,384,216 / 2,661,892 | 32.085 / 32.157 | 0.891269 / 0.899990 |
| Ducks Take Off / High / size | 39 | 1.258 / 1.464 | 0.821 / 1.457 | 127.0 / 40.0 | 2,314,599 / 2,264,078 | 2,384,216 / 2,333,456 | 32.085 / 31.695 | 0.891269 / 0.890797 |
| Bosphorus / High / PSNR | 30 | 2.788 / 3.464 | 1.632 / 3.459 | 228.5 / 69.1 | 1,919,349 / 4,121,729 | 1,990,732 / 4,241,468 | 40.520 / 40.599 | 0.958589 / 0.954256 |
| Bosphorus / High / size | 36 | 2.709 / 3.152 | 1.583 / 3.139 | 231.6 / 68.7 | 1,919,349 / 1,860,902 | 1,990,732 / 1,931,512 | 40.520 / 37.862 | 0.958589 / 0.927734 |

All five repetitions per configuration produce identical compressed bytes
for their respective encoder. FFmpeg independently decodes all output
pictures for PSNR and SSIM in presentation order. Relative presentation
times match the source exactly, and output DTS increases strictly. Resource
figures are medians and include input reads and transport writes. Quality
and packet validation run separately from timing.

[Process measurements](measurements.jsonl) · [Output validation](validation.jsonl) ·
[Commands and executable fingerprint](metadata.json) · [Workload manifest](workloads.json)

At the Main PSNR points, Mediana uses 1.45–1.78× the CPU time and 22–25%
of the reference peak RSS. Its output payloads range from 6.5% smaller on
Ducks Take Off to 13.3% larger on Bosphorus. The Bosphorus High PSNR point
uses 1.24× the CPU time and 2.15× the payload size. At 3.0% smaller payload
its High output is 2.66 dB lower in PSNR and 0.0309 lower in SSIM. Foreman
High also diverges more than Main at its size point, while Ducks Take Off
High is within 0.39 dB at 2.2% smaller payload.

Both Bosphorus High encoders output two I pictures, 60 P pictures and 58 B
pictures. At the PSNR point, Mediana's P pictures use 2,985,218 bytes versus
1,470,538 for x264. This accounts for 68.8% of the 2,202,380-byte payload gap
with identical picture-type counts. B pictures account for another 29.7%.
FFprobe groups bytes by decoded picture type on the same compressed output
fingerprints used in the paired measurements.
[Picture counts and payload by type](bosphorus-high-picture-types.json)

### x264 MB-tree control on Bosphorus

At 40.521 dB, disabling x264's macroblock-tree rate control increases the
payload from 1,919,349 to 2,051,269 bytes (+6.9%) with the same picture-type
counts. The closest x264 result with MB-tree disabled and PSNR matched to
Mediana is 40.594 dB and 2,101,624 bytes. Mediana's 40.599 dB point still
uses 1.96× that payload. All five control encodes preserve source-relative
presentation times, and the x264 bitstream settings confirm `mbtree=0`.
[Control settings, complete output validation and measurements](bosphorus-high-x264-mbtree.jsonl) ·
[x264 implementation](https://github.com/mirror/x264/blob/master/encoder/slicetype.c)

### Picture quality and macroblock modes on Bosphorus

The four outputs use identical picture types at every presentation position.
The P-picture quality of the Mediana PSNR point is 0.46 dB above x264, while
its B-picture quality is 0.22 dB below. Mediana uses 2.03× the x264 P payload
and 3.14× the B payload. The table shows the coded modes on all 489,600
macroblocks of the 60 P pictures in each output.

| Encoder and point | I / P / B PSNR (dB) | P skipped | P Intra16 | P small intra | P split inter | P non-skip inter QP p10 / p50 / p90 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| x264, CRF 25 | 42.09 / 40.89 / 40.12 | 39.01% | 4.03% | 25.78% | 11.58% | 25 / 28 / 31 |
| x264, MB-tree off at 40.594 dB | 43.44 / 41.04 / 40.11 | 38.48% | 4.19% | 26.64% | 11.69% | 25 / 28 / 31 |
| Mediana, QP 30 | 42.11 / 41.35 / 39.90 | 15.04% | 40.63% | 0.00% | 0.00% | 26 / 30 / 30 |
| Mediana, QP 36 | 39.14 / 38.49 / 37.27 | 12.08% | 46.76% | 0.00% | 0.00% | 32 / 36 / 36 |

The `qp+mb_type` FFprobe trace from the single-threaded decoder supplies
the 120×68 coded macroblock grid per picture. Small intra uses FFmpeg's
`i` class. Split inter includes its `+`, `-` and `|` partition flags.
The independent PSNR filter provides luma and chroma MSE in display order.
Group PSNR is computed from mean sample MSE. All four output fingerprints,
picture types and relative presentation timestamps match their corresponding
comparison points. [Summary and fingerprints](bosphorus-high-mode-summary.json) ·
[Per-picture counters and error](bosphorus-high-mode-pictures.jsonl) ·
[FFmpeg diagnostic field definitions](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/mpegutils.c)

## CPU profile

Four separate runs per selected workload sample the Native AOT leaf symbol
on logical CPU 2 at a nominal 2,503 µs interval. The compressed output
fingerprints match the paired runs. Chroma motion-cost interpolation and
CABAC bin writing account for the following leaf samples.

| Workload | Total | Chroma cost | CABAC bin writing |
| --- | ---: | ---: | ---: |
| Foreman High, PSNR point | 723 | 41 | 46 |
| Ducks Take Off Main, PSNR point | 3,157 | 310 | 231 |
| Bosphorus High, PSNR point | 5,443 | 351 | 336 |
| Bosphorus High, size point | 4,969 | 516 | 176 |

[Per-symbol samples and output fingerprints](profile.json)

## Inputs and reproduction

The Xiph Derf sources are [Foreman CIF](https://media.xiph.org/video/derf/y4m/foreman_cif.y4m)
and [Ducks Take Off](https://media.xiph.org/video/derf/y4m/ducks_take_off_420_720p50.y4m).
Foreman uses all 300 pictures at 352×288 and 30000/1001 fps. Ducks uses the
first 100 pictures at 1280×720 and 50 fps. The [UVG Bosphorus preparation](../2026-12-06-av1-uvg/README.md)
selects 120 pictures at 1920×1080 and 30 fps. The GOP lengths are 60, 100 and 60
pictures, respectively. FFmpeg adds explicit chroma metadata to the Xiph
Y4M headers. The visible sample hashes before and after this packaging step
agree on both selected sequences.

```sh
ffmpeg -nostdin -v error -xerror -i foreman_cif.y4m \
  -map 0:v:0 -an -pix_fmt yuv420p -f yuv4mpegpipe foreman-cif.y4m
ffmpeg -nostdin -v error -xerror -i ducks_take_off_420_720p50.y4m \
  -map 0:v:0 -an -frames:v 100 -pix_fmt yuv420p -f yuv4mpegpipe ducks-720p50-2s.y4m
mkdir -p scratch
python3 benchmarks/Mediana.MediaComparison/run_comparison.py \
  --manifest docs/performance/results/2026-12-10-avc-corpus-encode/workloads.json \
  --inputs inputs --mediana native/Mediana.OperationComparison \
  --scratch scratch --output results --revision 464d857c --cpus 0,6 --repeats 5
```
