# H.264 decode and encode measurements · December 1, 2026

Mediana revision `47003aa3`, .NET SDK 11.0.100, Release Linux x64 Native AOT.
The reference is Ubuntu FFmpeg 6.1.1-3ubuntu5 and its libx264 encoder.
The host runs Ubuntu 24.04 x64 and has an Intel Core i5-12450H with 39 GiB RAM.
Both processes used logical CPU 2 on a performance core, with one FFmpeg codec
thread and `DOTNET_PROCESSOR_COUNT=1` for Mediana. The inputs
and outputs used a warm file cache. Each workload used one untimed run per
implementation and three fresh-process pairs in reversed order on the middle
pair. CPU is process user plus system time. Elapsed time includes process
startup and output finalization. Peak RSS is the process high-water mark.

| Workload | Reference CPU / elapsed / RSS | Mediana CPU / elapsed / RSS |
| --- | ---: | ---: |
| Decode 360 frames at 720p12 and write SHA-256 frame hashes | 2.409 s / 2.410 s / 80.0 MB | 1.986 s / 1.986 s / 35.0 MB |
| Encode 72 frames at 720p12 to Main/CABAC and write MPEG-TS | 0.386 s / 0.397 s / 81.0 MB | 0.978 s / 0.979 s / 25.0 MB |

Each decode run matched all 360 visible YUV frame hashes. Each encode run
decoded to 72 frames with FFmpeg. The two encoders used QP26. Mediana's AVC
payload was 1,804,269 bytes at 48.29 dB YUV PSNR. libx264's payload was
1,534,120 bytes at 47.77 dB. Payload size is the sum of demuxed video packet
sizes. Both encode outputs repeated byte for byte across their three runs.

[Individual timings](measurements.jsonl) · [Output checks](validation.jsonl)

## Reproduce

Run from the repository root. Prepare the inputs once outside the timed runs.
The source is the tracked [720p MP4 fixture](../../../../tests/Mediana.Tests/Data/FrameRate/preview-hd.mp4).

```sh
sample=tests/Mediana.Tests/Data/FrameRate/preview-hd.mp4
ffmpeg -v error -threads 1 -stream_loop 9 -i "$sample" -map 0:v:0 -c copy -an decode.mp4
ffmpeg -v error -threads 1 -stream_loop 1 -i "$sample" -map 0:v:0 -an -pix_fmt yuv420p -threads 1 -f yuv4mpegpipe encode.y4m
dotnet publish benchmarks/Mediana.MediaComparison/Operations -c Release -r linux-x64 -o artifacts/bench
```

Input SHA-256:

- `decode.mp4` — `c0319590b38ca37231c01e75af72b28eb4ad58cba315cb245ee903f2680b831c`
- `encode.y4m` — `88baf0f38fc69943af5ac9fba4093d83fd3bfea145e0a6bb9edd9477d0fc6cfa`

```sh
DOTNET_PROCESSOR_COUNT=1 taskset -c 2 artifacts/bench/Mediana.OperationComparison video-pooled decode.mp4 mediana.hash
taskset -c 2 ffmpeg -v error -threads 1 -i decode.mp4 -an -c:v rawvideo -threads 1 -f framehash -hash sha256 ffmpeg.hash
DOTNET_PROCESSOR_COUNT=1 taskset -c 2 artifacts/bench/Mediana.OperationComparison h264-encode encode.y4m mediana.ts 26 0 24 cabac rd filter pooled
taskset -c 2 ffmpeg -v error -threads 1 -i encode.y4m -an -c:v libx264 -threads 1 -preset veryfast -profile:v main -bf 0 -refs 1 -g 24 -keyint_min 24 -sc_threshold 0 -qp 26 -f mpegts x264.ts
```

Compare frame hashes in display order. For both MPEG-TS outputs, sum each
video packet's size with `ffprobe`. Compare decoded frames with the source
Y4M using FFmpeg's `psnr` filter after resetting each stream's timestamps to
zero. Use distinct output files for every run.
