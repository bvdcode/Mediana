# Complete 720p H.264 MBAFF decode on Bosphorus

The input is a four-second, 120-picture excerpt of
[UVG Bosphorus](https://ultravideo.fi/dataset.html).
[Source Y4M preparation and SHA-256](../../2026-12-06-av1-uvg/bosphorus-input.json)

Prepare the original comparison bitstream with FFmpeg 6.1.1 and libx264.

```sh
ffmpeg -nostdin -v error -xerror -i bosphorus-1080p30-4s.y4m -an \
  -vf 'scale=1280:720:flags=lanczos' -filter_threads 1 \
  -c:v libx264 -preset veryfast -crf 23 -pix_fmt yuv420p -threads 2 \
  -flags +ilme+ildct \
  -x264-params 'tff=1:constrained-intra=1:keyint=60:min-keyint=60:scenecut=0:ref=3:bframes=3' \
  -f h264 bosphorus-mbaff-720p.h264
```

The stream contains MBAFF and constrained intra prediction. Its SHA-256 is
`e3521b88a0cfa4ed7b0758007ec9a6c7e74f299f2a3a565de44cd0484bc497f1`.

Three alternating process pairs per series decode and hash every displayed
picture using CPUs 2 and 4 on an Intel Core i5-12450H and RAM-backed storage.
Both Mediana builds use Linux x64 .NET 11 Native AOT. FFmpeg 6.1.1 uses one
decoder thread and one raw-video output thread.

All 120 frame hashes match between Mediana revisions `dbf8f0d1` and
`ec1246de` and FFmpeg. The Annex B input supplies no container timestamps.
The Mediana before-and-after CPU medians differ by 0.009 s with overlapping
ranges. All values in the table are medians with observed ranges.

| Series | Decoder | CPU (s) | Elapsed (s) | Peak RSS (MB) |
| --- | --- | ---: | ---: | ---: |
| Before and after | Mediana before | 3.407 (3.400–3.468) | 3.405 (3.396–3.470) | 36.4 (36.4–37.7) |
| Before and after | Mediana after | 3.398 (3.366–3.422) | 3.394 (3.362–3.417) | 36.3 (36.2–38.5) |
| Reference | FFmpeg | 0.812 (0.796–0.827) | 0.527 (0.501–0.544) | 81.5 (81.3–81.5) |
| Reference | Mediana after | 3.359 (3.338–3.371) | 3.355 (3.336–3.367) | 38.4 (36.2–38.4) |

[FFmpeg comparisons](measurements.jsonl) · [Validation](validation.jsonl) ·
[Commands](metadata.json) · [Before-and-after comparisons](before-after-measurements.jsonl) ·
[Before-and-after validation](before-after-validation.jsonl) · [Before-and-after commands](before-after-metadata.json)
