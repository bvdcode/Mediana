# Camera buffers and VP8 encoding

[Video reports](../../reports-video.md) · [API](../../../video-guide.md#camera-buffers-and-display-output) · [Input hashes](inputs.csv) · [Measurements](measurements.csv) · [Output checks](validation.csv)

## RGBA preparation before and after

The workload is twelve in-memory pictures passed through a new
`VideoPreparation` per sequence. Each output is an owned I420 frame.
The conversion reads two rows together, checks opacity and computes
four luma samples per row and two averaged chroma pairs with Vector128.
Odd edges and short tails use scalar arithmetic with the same coefficients.
The entire I420 output matched the previous implementation byte for byte.

| Size | Before, ms | After, ms | Speedup | CPU, ms before / after | Peak RSS, MiB before / after |
|---|---:|---:|---:|---:|---:|
| 160×96 | 1.391 | 0.194 | 7.17× | 1.392 / 0.195 | 48.3 / 48.8 |
| 641×359 | 20.330 | 2.792 | 7.28× | 20.338 / 2.797 | 58.2 / 58.8 |
| 1280×720 | 86.294 | 11.822 | 7.30× | 86.311 / 11.833 | 91.1 / 91.5 |
| 1920×1080 | 192.639 | 26.475 | 7.28× | 192.679 / 25.182 | 145.4 / 145.8 |

Managed allocations fell from 9,664 to 9,072 bytes per sequence.
Including VP8 encoding, elapsed time at 1280×720 fell from 151.73 to
75.61 ms. At 160×96 it fell from 2.83 to 1.66 ms. The VP8 payloads
were identical in both comparisons.

## Preparation and VP8 encoding

Values are **Mediana / SIPSorcery** per twelve pictures. The two encoders
used a key frame interval of eight and quantizer index 32 except for the
160×96 NV12 comparison. There the Mediana index was 30, selected from
29 through 32 by proximity to the measured reference PSNR. Index 32
produced 7,259 bytes at 39.87 dB on that input. The tables compare decoded
samples against the same independent I420 reference for each pair.
The smaller RGB input shows a large difference in chroma error before
encoding. Those rows measure two complete pipelines at different quality.

| Input | YUV PSNR, dB | VP8 bytes | Elapsed, ms | CPU, ms | Peak RSS, MiB | Allocations, KiB |
|---|---:|---:|---:|---:|---:|---:|
| 160×96 RGBA | 39.86 / 35.22 | 7384 / 17167 | 1.66 / 4.86 | 1.66 / 4.87 | 49.4 / 55.1 | 20.4 / 1141.7 |
| 160×96 RGB24 | 39.86 / 35.22 | 7384 / 17167 | 1.69 / 4.45 | 1.69 / 4.46 | 49.4 / 55.3 | 20.4 / 1141.7 |
| 160×96 BGRA | 39.86 / 35.22 | 7384 / 17167 | 1.81 / 4.36 | 1.82 / 4.37 | 49.3 / 55.2 | 20.4 / 1141.7 |
| 160×96 BGR24 | 39.86 / 35.22 | 7384 / 17167 | 1.66 / 4.71 | 1.67 / 4.71 | 49.2 / 55.2 | 20.4 / 1141.7 |
| 160×96 NV12 | 40.21 / 40.31 | 7672 / 16192 | 1.56 / 3.85 | 1.57 / 3.86 | 48.9 / 54.3 | 20.2 / 1141.7 |
| 1280×720 RGBA | 44.87 / 44.75 | 371691 / 506691 | 75.61 / 317.71 | 75.64 / 316.72 | 95.0 / 223.2 | 30.4 / 67803.8 |
| 1280×720 RGB24 | 44.87 / 44.75 | 371691 / 506691 | 89.41 / 290.13 | 89.45 / 287.64 | 84.6 / 212.4 | 30.4 / 67803.7 |
| 1280×720 BGRA | 44.87 / 44.75 | 371691 / 506691 | 74.56 / 307.89 | 74.59 / 306.19 | 95.2 / 223.0 | 30.4 / 67804.0 |
| 1280×720 BGR24 | 44.87 / 44.75 | 371691 / 506691 | 76.32 / 303.03 | 76.36 / 300.99 | 84.5 / 212.5 | 30.4 / 67803.9 |
| 1280×720 NV12 | 44.97 / 44.77 | 352961 / 480533 | 66.76 / 275.27 | 66.80 / 272.83 | 68.9 / 196.8 | 29.3 / 67803.8 |

Mediana also encoded 641×359 and 1920×1080. The reference VP8 encoder
requires dimensions divisible by 16. All 31 encoded sequences, including
the second quantizer on the small NV12 input, produced twelve frames each.
FFmpeg's VP8 decoder and libvpx returned identical I420 bytes for each
sequence. All Mediana outputs matched across Linux x64 JIT, Native AOT
and JIT with `DOTNET_EnableHWIntrinsic=0`.

## Direct conversion

Elapsed milliseconds for twelve pictures, **Mediana / SIPSorcery**.
Both sides write into preallocated storage. Mediana allocates 480 bytes
to configure RGB conversion, 288–304 bytes for repacking and zero for BGR
display output per sequence. SIPSorcery allocated zero bytes for these
operations. Reuse a configured converter to amortize setup across frames.

| Conversion | 160×96 | 641×359 | 1280×720 | 1920×1080 |
|---|---:|---:|---:|---:|
| RGBA → I420 | 0.1824 / 0.4215 | 2.7329 / 6.1802 | 10.8419 / 25.0138 | 26.2655 / 57.0615 |
| BGRA → I420 | 0.1831 / 0.4238 | 2.7077 / 6.2453 | 10.8178 / 25.0705 | 24.0123 / 56.8917 |
| RGB24 → I420 | 0.2085 / 0.4215 | 2.9140 / 6.3682 | 11.3474 / 25.1310 | 26.4871 / 57.0885 |
| BGR24 → I420 | 0.2085 / 0.4270 | 2.9533 / 6.2240 | 11.3623 / 27.1125 | 25.6415 / 58.5911 |
| NV12 → I420 | 0.0073 / 0.0146 | 0.1290 / 0.3157 | 1.0207 / 1.7552 | 2.3720 / 4.0819 |
| I420 → NV12 | 0.0070 / 0.0069 | 0.1128 / 0.1773 | 0.9679 / 1.3399 | 2.2656 / 3.2571 |
| NV12 → BGR24 | 0.1920 / 0.6823 | 2.7036 / 8.4412 | 10.5975 / 34.4420 | 24.0815 / 75.1907 |

Both directions of NV12 repacking reproduced the reference bytes for
every dimension. For the smallest I420 to NV12 case, a longer run of
10,000 sequences per process gave 7.5 / 7.9 microseconds per sequence
over seven processes. The ranges overlap (6.8–8.5 / 6.9–9.2 microseconds).

The [reference RGB converter](https://github.com/sipsorcery-org/sipsorcery/blob/4c9b48c211cbeae457d9390c174aa281a529e3b2/src/SIPSorceryMedia.Abstractions/PixelConverter.cs#L367-L387)
updates one chroma location for each source pixel. Mediana averages all
pixels in the cell before rounding. At 641×359, the RGB to I420 results
measured 91.13 dB in Mediana and 12.17–12.98 dB in the reference.
NV12 to BGR measured 108.28 and 5.85 dB respectively. These timings
include unequal results. The [reference BGR path](https://github.com/sipsorcery-org/sipsorcery/blob/4c9b48c211cbeae457d9390c174aa281a529e3b2/src/SIPSorceryMedia.Abstractions/PixelConverter.cs#L814-L832)
advances chroma by the luma width, while a 641-column NV12 row needs
642 chroma bytes.

## Reproduction

- Linux x64, Core i5-12450H, .NET SDK 11.0.100 and runtime 11.0.0,
  Release. Compare Mediana `5270a485` and `2ce4f2bf` with
  `SIPSorcery.VP8` and `SIPSorceryMedia.Abstractions` 10.0.22.
  Time each library in its own process pinned to logical CPU 4 with
  `DOTNET_PROCESSOR_COUNT=1` and `DOTNET_TieredCompilation=0`.
- Use FFmpeg 6.1.1 to prepare the first 12 pictures of
  [preview-hd.mp4](../../../../tests/Mediana.Tests/Data/FrameRate/preview-hd.mp4).
  Run the following once per size for each of rgba, nv12 and yuv420p.
  Derive RGB24, BGR24 and BGRA from the exact RGBA bytes by channel
  selection. Load the frames once, with packed strides and a 1/30 clock.

```sh
ffmpeg -threads 1 -i preview-hd.mp4 -an -filter_threads 1 -frames:v 12 \
  -vf "scale=$width:$height:out_color_matrix=bt601" -pix_fmt "$format" \
  -threads 1 -c:v rawvideo -f rawvideo "$output"
```

- Configure full-range sRGB input and limited-range BT.601 YUV with
  centered chroma. Use `RgbaToYuv420.Write`, `Yuv420Repack.Write`
  or `PackedRgbWriter.Write` with four-byte-aligned BGR stride for direct
  output. Compare the buffer writer overloads of `PixelConverter.ToI420`,
  `I420toNV12` and `NV12toBGR`. For encoded packets compare
  `VideoPreparation.Apply` plus `Vp8Encoder` with the
  [VP8Codec buffer writer](https://github.com/sipsorcery-org/sipsorcery/blob/4c9b48c211cbeae457d9390c174aa281a529e3b2/src/Codecs/SIPSorcery.VP8/VP8Codec.cs#L293-L315).
  Use a shared array pool for Mediana and reuse the output writer.
- Warm up with two complete sequences, then time the sequence counts
  in the measurements CSV. Recreate the converters and encoders per
  sequence. Include SHA-256 of the first 32 bytes of each uncoded output
  or all packet bytes. Exclude file reads and independent validation.
  Report medians of three separate processes, alternating launch order.
  Divide elapsed time, process CPU and total managed allocation deltas
  by sequence count. Peak working set includes all preloaded pictures,
  runtime, pools and warmup.
- Validate full output separately. Compute luma as
  `L = 0.299 R + 0.587 G + 0.114 B`, then `Y = 16 + L × 219/255`.
  Average `(B − L)/1.772` and `(R − L)/1.402` over the visible part of
  each 2×2 group, scale by 224/255, add 128 and round to nearest.
  For NV12, deinterleave the original bytes. For BGR, replicate chroma,
  invert the matrix in double precision and exclude padding.
  Compute PSNR from mean squared error over all active bytes with peak 255.
  In the validation CSV, output hashes cover the complete written buffer
  or concatenated VP8 payloads without framing. Picture hashes cover those
  same buffers for conversions and decoded planar samples for VP8.
