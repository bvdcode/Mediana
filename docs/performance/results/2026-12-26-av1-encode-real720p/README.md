# AV1 encoding on real 720x404 video

This comparison encodes the first 60 frames of the real 30 fps `real-720p.y4m`
source into AV1 Main MP4. Mediana uses quantizer index 55 and a 30-picture
key-frame interval. FFmpeg 6.1.1 uses libaom with CRF 32, `cpu-used 8`, no
lookahead and one worker. Quantizer 55 was selected after testing indices 50
through 80 by decoded PSNR.

| Engine | CPU | Elapsed | Peak RSS | MP4 bytes | Video payload | PSNR | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1/libaom | 2.628 s | 2.629 s | 77.9 MiB | 16,391 | 15,301 | 51.781 dB | 0.994141 |
| Mediana | 0.907 s | 0.926 s | 29.9 MiB | 128,683 | 127,201 | 51.682 dB | 0.993849 |

At this PSNR-matched point Mediana used 65.5% less CPU time, 64.8% less
elapsed time and 61.7% less peak RSS. Its MP4 was 7.85 times larger. The
decoded PSNR difference was 0.10 dB and SSIM differed by 0.000292. This is one
real-video fixture with a calibrated quantizer and does not establish a general
AV1 rate-distortion result. All 60 frames and presentation timestamps were
validated.

The raw per-process counters and output hashes are in `measurements.jsonl`. The
full decoded quality and timing record is in `validation.jsonl`. The tested
quantizer points are in `calibration.jsonl`.

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 -o artifacts/comparison/operations -p:PublishAot=true
Mediana.OperationComparison av1-encode real-720p.y4m mediana.mp4 60 55 30
ffmpeg -nostdin -v error -xerror -threads 1 -i real-720p.y4m -frames:v 60 -an \
  -c:v libaom-av1 -threads 1 -cpu-used 8 -lag-in-frames 0 -row-mt 0 -g 30 \
  -crf 32 -b:v 0 -pix_fmt yuv420p -fps_mode passthrough \
  -colorspace bt709 -color_trc bt709 -color_primaries bt709 -color_range tv \
  -movflags +faststart reference.mp4
```
