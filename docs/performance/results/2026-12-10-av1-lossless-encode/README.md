# AV1 lossless intra encoding on Xiph and UVG

[Encoding workloads](../../video-encoding.md) · [AV1 reports](../../reports-av1.md) ·
[Lossy libaom references](../2026-12-10-av1-encode-reference/README.md)

`Av1LosslessEncoderFactory` produces a Main-profile AV1 key picture for each
8-bit progressive source picture. The first implementation uses 8×8 coding
blocks and reversible 4×4 transforms. The encoder uses managed media buffers
and publishes each completed frame without copying its encoded payload.
[AV1 coefficient syntax](https://aomediacodec.github.io/av1-spec/#coefficients-syntax) ·
[Reversible transform](https://aomediacodec.github.io/av1-spec/#inverse-walsh-hadamard-transform-process)

## Independent encoder comparison

Three alternating fresh-process pairs read the same YUV4MPEG2 input and write
low-overhead OBUs to the same overlay filesystem. The runs use logical
CPU 6 of an Intel Core i5-12450H. Mediana uses Linux x64 .NET 11 Native AOT and
pooled media buffers. FFmpeg 6.1.1 runs libaom 3.8.2 with one encoder thread,
`allintra` usage, `cpu-used=8` and lossless quantization.

Output validation uses FFmpeg with libdav1d 1.4.1 outside timing. Every decoded
Y, U and V sample matches the source. The sample size and ordered SHA-256
of every visible picture are checked. All output sizes below refer to the
complete OBU files. Elapsed time includes file I/O and scheduling.

| Source | Frames | libaom CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | OBU bytes, libaom / Mediana |
| --- | ---: | ---: | ---: | ---: |
| Xiph Foreman, 352×288 | 300 | 10.61 s / 10.64 s / 63.7 MB | 3.74 s / 3.89 s / 14.2 MB | 21,529,396 / 23,649,049 |
| Xiph Ducks Take Off, 1280×720 | 100 | 41.07 s / 42.45 s / 91.3 MB | 14.68 s / 14.87 s / 19.4 MB | 79,423,281 / 90,438,618 |
| UVG Bosphorus, 1920×1080 | 120 | 65.99 s / 68.62 s / 123.1 MB | 25.07 s / 25.26 s / 24.5 MB | 121,125,915 / 133,677,619 |

[Process measurements](measurements.jsonl) · [Independent validation](validation.jsonl) ·
[Input fingerprints](inputs.jsonl) · [Builds and settings](metadata.json)

## Coefficient context optimization

The CPU profile on a 50-picture prefix of Ducks Take Off attributes 562 of
3,142 samples to coefficient neighbor lookup. The updated encoder stores the
two clipped level magnitudes in one padded 4×4 coefficient map. This shares
the right, lower and lower-right neighbor reads across both contexts, and
uses zero padding to represent neighbors beyond the transform.

Three fresh-process pairs per workload alternate the two Mediana revisions
on logical CPU 2. Each pair produces identical compressed bytes. The full
OBU fingerprints also match the streams independently decoded for the initial
libaom comparison.

| Source | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| Xiph Foreman, 352×288 | 3.92 s / 3.93 s / 14.2 MB | 3.37 s / 3.38 s / 14.0 MB | -14.0% |
| Xiph Ducks Take Off, 1280×720 | 15.00 s / 15.15 s / 19.5 MB | 12.27 s / 12.59 s / 19.4 MB | -18.2% |
| UVG Bosphorus, 1920×1080 | 25.57 s / 25.80 s / 29.5 MB | 21.72 s / 22.00 s / 24.5 MB | -15.1% |

[Paired runs and output fingerprints](measurements.jsonl) · [CPU profile](profile.json)

## Reproduction

Prepare Xiph sources with the YUV4MPEG2 chroma field present. The normalized
inputs have the same visible sample hashes as the matching source frames.
Use the [UVG Bosphorus preparation](../2026-12-06-av1-uvg/README.md) for
the four-second 1080p30 input.

```sh
ffmpeg -nostdin -v error -xerror -threads 1 -i foreman_cif.y4m \
  -map 0:v:0 -an -frames:v 300 -pix_fmt yuv420p -f yuv4mpegpipe foreman.y4m
ffmpeg -nostdin -v error -xerror -threads 1 -i ducks_take_off_420_720p50.y4m \
  -map 0:v:0 -an -frames:v 100 -pix_fmt yuv420p -f yuv4mpegpipe ducks.y4m

dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 -p:PublishAot=true -o av1-benchmark

# Use 300 frames for Foreman, 100 for Ducks Take Off and 120 for Bosphorus.
taskset -c 6 /usr/bin/time -f '%e %U %S %M' av1-benchmark/Mediana.OperationComparison \
  av1-lossless-encode input.y4m mediana.obu 120
taskset -c 6 /usr/bin/time -f '%e %U %S %M' ffmpeg -nostdin -v error -xerror -n \
  -threads 1 -i input.y4m -map 0:v:0 -an -frames:v 120 -pix_fmt yuv420p \
  -c:v libaom-av1 -threads 1 -usage allintra -cpu-used 8 -crf 0 -b:v 0 \
  -g 0 -lag-in-frames 0 -row-mt 0 -aom-params lossless=1 -f obu libaom.obu

ffmpeg -nostdin -v error -xerror -threads 1 -i input.y4m -frames:v 120 \
  -map 0:v:0 -an -pix_fmt yuv420p -c:v rawvideo -threads 1 -fps_mode passthrough \
  -f framehash source.framehash
ffmpeg -nostdin -v error -xerror -f obu -c:v libdav1d -threads 1 -i mediana.obu \
  -map 0:v:0 -an -pix_fmt yuv420p -c:v rawvideo -threads 1 -fps_mode passthrough \
  -f framehash mediana.framehash
```

Compare the sample byte counts and hashes in the final two columns of the
framehash files in output order. Use the AV1 packet API for timestamp and
duration checks, since raw OBU has no container presentation timeline.
