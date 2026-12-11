# Quantized AV1 Main encoding on Xiph and UVG

[Encoding workloads](../../video-encoding.md) · [AV1 reports](../../reports-av1.md) ·
[Lossless encoding comparison](../2026-12-10-av1-lossless-encode/README.md)

The Mediana encoder reads 8-bit progressive YUV4MPEG2 and writes indexed
AV1 Main MP4 with an independently coded picture per sample. It uses
quantized 8×8 luma and 4×4 chroma transforms. Luma prediction selects DC,
vertical or horizontal prediction from reconstructed neighbors. The
prediction workspace keeps one top row and the edge of one superblock per
plane. All three tests use the same encoder and container APIs.
[AV1 coefficient syntax](https://aomediacodec.github.io/av1-spec/#coefficients-syntax) ·
[AV1 in ISO BMFF](https://aomediacodec.github.io/av1-isobmff/#sampleformat)

## Comparison with libaom

Both encoders consume the same prepared inputs and write a faststart MP4.
Three fresh-process repetitions per workload alternate the reference
and Mediana encodes. Within each workload all processes are pinned to the
same logical CPU. Other workloads and corpus checks can run concurrently
on separate physical cores. Mediana uses Linux x64 .NET 11 Native AOT and
pooled media buffers. FFmpeg 6.1.1 uses libaom 3.8.2 with one thread.

The libaom runs use inter prediction. At each source's reference setting,
calibration selects the Mediana quantizer with the closest decoded PSNR
and the quantizer with the closest compressed video payload. These are
separate observations. The comparison also records SSIM and complete
MP4 file sizes.

Values are medians and use libaom / Mediana order.

| Source and target | Mediana Q index | CPU s, libaom / Mediana | Elapsed s | Peak RSS MB | Payload bytes | MP4 bytes | PSNR dB | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Xiph Foreman, 352×288 / PSNR | 65 | 20.15 / 2.85 | 20.16 / 2.86 | 70.2 / 14.4 | 1,328,981 / 6,206,652 | 1,331,075 / 6,212,206 | 42.346 / 42.304 | 0.977824 / 0.976820 |
| Xiph Foreman, 352×288 / size | 177 | 20.15 / 1.59 | 20.16 / 1.60 | 70.2 / 14.4 | 1,328,981 / 1,334,413 | 1,331,075 / 1,339,967 | 42.346 / 32.282 | 0.977824 / 0.877496 |
| Xiph Ducks Take Off, 1280×720 / PSNR | 134 | 40.45 / 7.19 | 40.49 / 7.19 | 224.7 / 15.6 | 2,701,053 / 10,426,082 | 2,702,347 / 10,428,437 | 35.047 / 35.070 | 0.940267 / 0.937590 |
| Xiph Ducks Take Off, 1280×720 / size | 209 | 40.45 / 4.79 | 40.49 / 4.80 | 224.7 / 18.2 | 2,701,053 / 2,732,266 | 2,702,347 / 2,734,621 | 35.047 / 28.350 | 0.940267 / 0.793531 |
| UVG Bosphorus, 1920×1080 / PSNR | 115 | 54.20 / 12.73 | 54.27 / 12.74 | 369.7 / 18.6 | 1,425,236 / 8,511,636 | 1,426,598 / 8,514,311 | 42.044 / 42.085 | 0.967547 / 0.963620 |
| UVG Bosphorus, 1920×1080 / size | 218 | 54.20 / 8.55 | 54.27 / 8.55 | 369.7 / 21.8 | 1,425,236 / 1,434,637 | 1,426,598 / 1,437,312 | 42.044 / 33.897 | 0.967547 / 0.869776 |

[Process measurements](measurements.jsonl) · [Complete output checks](validation.jsonl) ·
[Quantizer calibration](calibration.jsonl) · [Build and workload settings](metadata.json)

At the PSNR points the encoders are within 0.05 dB. The Mediana payloads
are 3.86–5.97× larger. At the size points, payload differs by at most
1.2% and Mediana PSNR is 6.70–10.06 dB lower.

## Foreman all-intra control

On Foreman, libaom at `allintra`, speed 8 and CRF 16 reaches 42.349 dB
and 4,753,353 payload bytes. At 42.304 dB Mediana uses 6,206,652 bytes,
31% more than this all-intra control and 4.67× the regular inter-coded
libaom reference. The all-intra control uses zero lookahead.
[Foreman controls and complete sample checks](foreman-intra-control.jsonl)

## Validation

Independent decoding checks every Mediana frame through libdav1d and
compares the native sample hashes with Mediana's own decoder. FFprobe
checks frame counts, source-relative presentation times, strictly
increasing DTS and encoded packet bytes. PSNR and SSIM compare the decoded
pictures with the original YUV samples. Subsequent repetitions reproduce
the fingerprints of the fully verified outputs.

Three additional Foreman lossless pairs on CPU 2 produced identical OBU
bytes. Median CPU times were 3.35 s before adding quantized encoding and
3.34 s with both modes present. [Lossless regression](lossless-regression.jsonl)

## Reproduction

Use the [normalized Foreman and Ducks Take Off inputs](../2026-12-10-av1-lossless-encode/README.md#reproduction)
and the [four-second UVG Bosphorus input](../2026-12-06-av1-uvg/README.md).
Use 300, 100 and 120 frames, respectively.

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 -p:PublishAot=true -o av1-benchmark

taskset -c "$cpu" /usr/bin/time -f '%e %U %S %M' av1-benchmark/Mediana.OperationComparison \
  av1-encode input.y4m mediana.mp4 "$frames" "$quantizer"

taskset -c "$cpu" /usr/bin/time -f '%e %U %S %M' ffmpeg -nostdin -nostats -v error -xerror -n \
  -threads 1 -i input.y4m -map 0:v:0 -an -frames:v "$frames" -c:v libaom-av1 -threads 1 \
  -cpu-used "$speed" -lag-in-frames "$lag" -row-mt 0 -g "$gop" -crf "$crf" -b:v 0 \
  -pix_fmt yuv420p -fps_mode passthrough -colorspace bt709 -color_trc bt709 \
  -color_primaries bt709 -color_range tv -movflags +faststart libaom.mp4

av1-benchmark/Mediana.OperationComparison video-corpus mediana.mp4 mediana.framehash 0
ffmpeg -nostdin -v error -xerror -c:v libdav1d -threads 1 -i mediana.mp4 \
  -map 0:v:0 -an -c:v rawvideo -pix_fmt yuv420p -threads 1 -fps_mode passthrough -f framehash independent.framehash
```

The libaom speed, lookahead, GOP and CRF settings are 6/0/60/30 for Foreman,
7/19/100/32 for Ducks Take Off and 7/19/60/32 for Bosphorus. Compare the last
two framehash fields in presentation order. The
[`video_quality` validator](../../../../benchmarks/Mediana.MediaComparison/media_validation.py)
measures PSNR and SSIM once per fully checked output.
