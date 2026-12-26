# VP8 encoding on real 720x404 video

This comparison encodes the first 60 frames of the real 30 fps `real-720p.y4m`
source from the local video corpus into VP8 WebM. Mediana uses quantizer 32 and
a 30-picture key-frame interval. FFmpeg 6.1.1 uses libvpx with CRF 32,
`deadline good`, `cpu-used 4` and one worker. Both outputs are decoded against
an FFV1 copy of the same Y4M frames outside the timed operation.

| Engine | CPU | Elapsed | Peak RSS | WebM bytes | PSNR | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1/libvpx | 183.1 ms | 183.8 ms | 62.6 MiB | 32,617 | 46.57 dB | 0.992605 |
| Mediana | 208.7 ms | 209.0 ms | 15.3 MiB | 75,861 | 47.90 dB | 0.989328 |

Mediana used 75.5% less peak RSS. Its CPU time was 14.0% higher and its output
was 132.6% larger. PSNR favoured Mediana by 1.32 dB, while SSIM favoured libvpx
by 0.003277. This is one real-video fixture at matched quantizer/CRF labels,
so the size-quality trade-off needs further calibration before general claims.
All 60 frames and presentation timestamps were validated.

The raw per-process counters and output hashes are in `measurements.jsonl`.
The full decoded quality and timing record is in `validation.jsonl`.

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 -o artifacts/comparison/operations -p:PublishAot=true
Mediana.OperationComparison vp8-encode real-720p.y4m mediana.webm 60 32 30
ffmpeg -nostdin -v error -xerror -threads 1 -i real-720p.y4m -frames:v 60 -an \
  -c:v libvpx -crf 32 -b:v 0 -g 30 -deadline good -cpu-used 4 -threads 1 reference.webm
```
