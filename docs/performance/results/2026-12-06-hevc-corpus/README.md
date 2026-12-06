# HEVC corpus decode

The [Foreman CIF source](https://media.xiph.org/video/derf/y4m/foreman_cif.y4m)
contains 300 frames at 352 × 288 and 30000/1001 fps. Its Y4M SHA-256 is
`b0e3c35eff9fe1da91521a02eb9f0e3ef4bc5aec341ecef1567cd87f1711267b`.

Both encoded inputs contain the complete sequence. Generate Main with FFmpeg
6.1.1 and libx265 using the following command.

```sh
ffmpeg -nostdin -v error -i foreman_cif.y4m -map 0:v:0 -an \
  -c:v libx265 -preset medium \
  -x265-params pools=none:frame-threads=1:log-level=error:keyint=60 \
  -pix_fmt yuv420p -profile:v main -crf 24 foreman-hevc-main.mp4
```

For Main 10, use `-pix_fmt yuv420p10le -profile:v main10` and output
`foreman-hevc-main10.mp4`.

| Input | Bytes | SHA-256 |
| --- | ---: | --- |
| `foreman-hevc-main.mp4` | 538,233 | `0f44b86cb7a20b017f2cf632ff9de11e5235ab2357d10eb8584d5ed7611e103c` |
| `foreman-hevc-main10.mp4` | 533,771 | `c48986003bea79b44745760dea6e1de827ca5b9591e8a5d43e0289c2b90bb043` |

## Decode results

Mediana `8f98ddee` ran on .NET 11 Native AOT for Linux x64. Five alternating
fresh-process pairs with FFmpeg 6.1.1 used two physical P cores, logical CPUs
2 and 4 on an Intel Core i5-12450H. FFmpeg used two decoder threads and one
frame output thread. The host was also running corpus transfers and an AOT
build on other cores. Each timed call demuxed the full MP4 and wrote SHA-256
hashes of native YUV frames. All 300 frame hashes, presentation timestamps
and durations matched in each pair at both bit depths.

| Workload | Decoder | CPU (s) | Elapsed (s) | Peak RSS (MB) |
| --- | --- | ---: | ---: | ---: |
| `hevc-decode-main` | FFmpeg | 0.323 (0.319–0.333) | 0.254 (0.222–0.954) | 69.9 (69.2–70.1) |
| `hevc-decode-main` | Mediana | 1.054 (1.042–1.065) | 1.036 (1.022–1.054) | 23.3 (23.2–23.6) |
| `hevc-decode-main10` | FFmpeg | 0.454 (0.453–0.477) | 0.320 (0.291–0.330) | 72.6 (72.4–73.1) |
| `hevc-decode-main10` | Mediana | 1.017 (1.004–1.037) | 1.005 (0.987–3.019) | 25.8 (24.8–26.2) |

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Run metadata](metadata.json) · [Video comparisons](../../video.md)
