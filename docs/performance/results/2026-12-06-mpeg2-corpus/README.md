# MPEG-2 corpus decode

The comparison uses four original [FATE MPEG-2 files](https://fate-suite.ffmpeg.org/mpeg2/)
and a 720p30 transport stream prepared from [Xiph Chimera Aerial](https://media.xiph.org/video/derf/Chimera/Netflix_Aerial_4096x2160_60fps_10bit_420.y4m).
Each timed operation opens the complete input, decodes the selected track to EOF
and writes SHA-256 frame hashes. Both processes share logical CPUs 2 and 4 on an
Intel Core i5-12450H. FFmpeg 6.1.1 uses two decode threads and one output thread.
Mediana runs as .NET 11 Native AOT for Linux x64. Five fresh-process pairs
alternate engine order. The input files and framehash outputs are RAM-backed.

## Complete decode against FFmpeg

The table compares `fbc6c776` with FFmpeg 6.1.1. Each cell lists medians for
CPU time, elapsed time and decimal peak RSS.

| Input | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS |
| --- | ---: | ---: |
| FATE single-picture VOB | 36.4 ms / 36.5 ms / 56.8 MB | 14.1 ms / 13.7 ms / 18.9 MB |
| FATE still-picture VOB | 37.2 ms / 37.8 ms / 58.2 MB | 18.1 ms / 16.5 ms / 19.5 MB |
| FATE MatrixBench | 56.7 ms / 54.9 ms / 57.6 MB | 36.0 ms / 35.0 ms / 19.1 MB |
| FATE XDCAM 4:2:2 | 53.7 ms / 51.7 ms / 58.8 MB | 47.5 ms / 44.8 ms / 20.1 MB |
| Aerial 720p30 | 1,792 ms / 1,395 ms / 74.4 MB | 1,882 ms / 1,828 ms / 37.5 MB |

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Run metadata and input digests](metadata.json)

## Motion compensation

The Aerial profile in `839e284a` recorded 350 MPEG-2 decoder stack samples
with a randomized sampling delay of 3–7 ms. Motion interpolation was the
leaf in 157 samples. `fbc6c776` uses the same SIMD half-sample filter for
MPEG-2 and MPEG-4 Visual interior blocks. The filter retains the
[H.262](https://www.itu.int/rec/T-REC-H.262/en) rounding for MPEG-2 and the
stream-controlled rounding for MPEG-4 Visual.

All frame hashes and clocks matched before and after the change in five
alternating pairs on each of the five MPEG-2 inputs and two FATE MPEG-4 Visual
inputs. Medians below show CPU time, elapsed time and decimal peak RSS.

| Input | Before CPU / elapsed / RSS | After CPU / elapsed / RSS |
| --- | ---: | ---: |
| Aerial 720p30 | 2,461 ms / 2,462 ms / 37.6 MB | 1,845 ms / 1,798 ms / 37.6 MB |
| FATE MatrixBench | 42.9 ms / 42.3 ms / 19.1 MB | 35.9 ms / 35.6 ms / 19.3 MB |
| FATE XDCAM 4:2:2 | 49.5 ms / 47.0 ms / 20.2 MB | 46.3 ms / 45.4 ms / 20.1 MB |
| FATE MPEG-4 Visual fragmented MP4 | 29.9 ms / 26.5 ms / 19.8 MB | 29.1 ms / 26.4 ms / 19.9 MB |
| FATE MPEG-4 Visual packed B-pictures | 22.5 ms / 22.6 ms / 19.8 MB | 22.9 ms / 21.8 ms / 19.8 MB |

[Profile](profile.json) · [Before/after runs](motion-measurements.jsonl) ·
[Exact frame verification](motion-validation.jsonl) · [Motion run metadata](motion-metadata.json)

## Output verification

Presentation timestamps, durations, frame counts and visible plane sizes agree
for every frame. Frame hashes differ between decoders. The independent native
sample comparison below measures that difference without image conversion.

| Input | Profile / sample layout | Frames | Decoded bytes per engine | Max error Y / Cb / Cr | PSNR (dB) |
| --- | --- | ---: | ---: | ---: | ---: |
| `dvd_single_frame.vob` | Main / 4:2:0 | 1 | 622,080 | 1 / 1 / 1 | 72.68 |
| `dvd_still_frame.vob` | Main / 4:2:0 | 1 | 622,080 | 1 / 1 / 1 | 68.57 |
| `matrixbench_mpeg2.lq1.mpg` | Main / 4:2:0 | 25 | 6,336,600 | 2 / 1 / 1 | 69.50 |
| `xdcam8mp2-1s_small.ts` | 4:2:2 / 4:2:2 | 18 | 4,665,600 | 2 / 2 / 3 | 64.63 |
| `xiph-aerial-mpeg2-720p.ts` | Main / 4:2:0 | 360 | 497,664,000 | 3 / 2 / 2 | 66.09 |

For sample validation, run `video-corpus-yuv input output.yuv 0` with Mediana.
For FFmpeg use native `-pix_fmt yuv420p` or `yuv422p`, `-map 0:0`,
`-fps_mode passthrough`, and `-f rawvideo`. PSNR uses a peak value of 255
and the mean squared error across all native samples.
[Sample errors and native output digests](sample-quality.jsonl)

## Remaining cases

This revision lacks an elementary stream reader for `hhi_burst_422_short.bits`,
`sony-ct3.bs` and `tcela-6.bits`. [Later elementary stream results](../2026-12-06-mpeg2-elementary/README.md)
verify Tcela to EOF. `mpeg2_field_encoding.ts` ends with 60 bytes of an
incomplete 188-byte transport packet. `t.mpg` uses separately coded top and
bottom field pictures. Encoding remains a separate open operation for Main
and 4:2:2.

## Aerial input preparation

The downloaded `Netflix_Aerial_4096x2160_60fps_10bit_420.y4m` has SHA-256
`d7434df5a5c877d152bac7fddefc30b0088ddcce9f193ccb5a2727177f498aa0`.
FFmpeg 6.1.1 generated the input outside the timed runs.

```sh
ffmpeg -nostdin -v error -xerror -threads 1 -filter_threads 2 \
  -i Netflix_Aerial_4096x2160_60fps_10bit_420.y4m -map 0:v:0 -t 12 \
  -vf 'crop=3840:2160,scale=1280:720:flags=area,fps=30,format=yuv420p' \
  -c:v mpeg2video -threads 2 -g 30 -bf 2 -b:v 8M -maxrate 12M -bufsize 4M \
  -f mpegts xiph-aerial-mpeg2-720p.ts
```
