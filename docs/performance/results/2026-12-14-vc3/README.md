# VC-3 decoding in MOV and elementary streams

[Performance index](../../README.md) · [VC-3 API](../../../vc3.md)

Three pairs of decode-only runs, pinned to logical CPU 4 of an Intel
Core i5-12450H. Mediana uses .NET 11 Linux x64 Release Native AOT.
FFmpeg 6.1.1 uses one decode thread and one output thread. Both decode
all pictures to EOF and discard the decoded data. The input files
reside on tmpfs. The columns show median elapsed time, process CPU
time and peak resident memory. MB are decimal.

A separate run decodes and compares every sample and checks all
presentation timestamps and frame durations as exact rational values.
For 4:4:4 inputs with alternate color coding, comparison is in planar
GBR. FFmpeg exposes the coded channels. Apply the SMPTE BT.709 inverse
matrix to macroblocks whose alternate-color flag is set, with chroma
centered on the bit-depth midpoint, and reorder the direct RGB
macroblocks to GBR. The RGB conversion covers the complete visible
raster, including partial macroblocks at the right and bottom edges.
All other rows compare the original planar Y/Cb/Cr values.

| Input | Pictures | Input bytes | FFmpeg elapsed / CPU / RSS | Mediana elapsed / CPU / RSS | PSNR / maximum sample error |
| --- | ---: | ---: | ---: | ---: | ---: |
| FATE dnxhd100_cid1260.mov, 1440×1080 adaptive macroblocks | 1 | 418,763 | 0.047 s / 0.046 s / 57.7 MB | 0.025 s / 0.024 s / 19.8 MB | 56.18 dB / 3 |
| FFmpeg Samples 4876, 1440×1080 DNxHD 100 MOV | 11 | 4,596,632 | 0.131 s / 0.130 s / 61.9 MB | 0.216 s / 0.216 s / 23.3 MB | 56.47 dB / 4 |
| FFmpeg Samples 6318, 1080p DNxHD MOV with four mono tracks | 76 | 71,485,498 | 1.106 s / 1.106 s / 66.4 MB | 2.720 s / 2.719 s / 26.3 MB | 52.78 dB / 8 |
| Xiph Blue Sky, 1080p25 DNxHD at 120 Mbit/s in MOV | 90 | 54,559,947 | 0.959 s / 0.958 s / 64.3 MB | 2.249 s / 2.248 s / 25.8 MB | 55.87 dB / 5 |
| FATE dnxhr_cid1274.dnxhr, 4K DNxHR LB | 4 | 2,998,272 | 0.142 s / 0.141 s / 86.5 MB | 0.188 s / 0.187 s / 50.7 MB | 52.34 dB / 13 |
| FATE DNxHR LB prefix, 256×1536 | 5 | 184,320 | 0.036 s / 0.035 s / 54.8 MB | 0.014 s / 0.013 s / 18.9 MB | 54.13 dB / 16 |
| FATE DNxHR LB prefix, 256×1716 | 5 | 204,800 | 0.036 s / 0.036 s / 54.4 MB | 0.014 s / 0.014 s / 18.9 MB | 54.13 dB / 21 |
| FATE DNxHR LB prefix, 256×2048 | 5 | 245,760 | 0.039 s / 0.038 s / 55.2 MB | 0.017 s / 0.016 s / 18.9 MB | 54.34 dB / 16 |
| FATE DNxHR LB prefix, 256×2160 | 5 | 245,760 | 0.038 s / 0.038 s / 55.2 MB | 0.017 s / 0.017 s / 18.9 MB | 54.37 dB / 21 |
| FATE DNxHR LB prefix, 256×3212 | 5 | 368,640 | 0.043 s / 0.042 s / 56.2 MB | 0.023 s / 0.023 s / 18.9 MB | 54.48 dB / 22 |
| Xiph Ducks Take Off, 720p50 DNxHR SQ MOV | 120 | 31,949,715 | 0.583 s / 0.582 s / 59.0 MB | 1.435 s / 1.432 s / 19.7 MB | 50.14 dB / 14 |
| Xiph Aerial, 1080p60 DNxHR HQX 10-bit MOV | 150 | 137,627,023 | 2.603 s / 2.597 s / 73.6 MB | 5.862 s / 5.859 s / 34.9 MB | 46.08 dB / 96 |
| FATE dnxhr_cid1271_12bit.mov, DNxHR HQX | 1 | 918,983 | 0.041 s / 0.041 s / 62.7 MB | 0.013 s / 0.013 s / 26.0 MB | 51.46 dB / 424 |
| FATE dnxhr444_cid1270.mov, 10-bit GBR | 1 | 1,430,841 | 0.073 s / 0.072 s / 64.6 MB | 0.057 s / 0.057 s / 27.7 MB | 60.73 dB / 8 |
| FFmpeg Samples 8157, DCI 4K DNxHR 444 10-bit MOV | 2 | 15,541,680 | 0.148 s / 0.147 s / 165.4 MB | 0.213 s / 0.213 s / 77.7 MB | 76.98 dB / 3 |
| FFmpeg Samples 8157, DCI 4K DNxHR 444 12-bit MOV | 2 | 15,541,680 | 0.144 s / 0.143 s / 164.9 MB | 0.244 s / 0.244 s / 130.5 MB | 75.40 dB / 9 |

The six elementary streams and ten MOV files yielded 483 pictures
with matching clocks. The 1271 HQX comparisons show a material
difference between decoders. Mediana uses the D.1 quantization weights
specified for 1271 by SMPTE ST 2019-1. FFmpeg 6.1.1 selects the weights
it uses for 1241, corresponding to D.4. Treat the measured HQX sample
differences as a comparison of decoder outputs.

The 4:4:4 comparison requires the macroblock-level color conversion
above. The two DCI 4K clips signal both coded color spaces within one
picture. A single frame-wide color transform gives invalid sample
comparisons for these files.

Separately, the Avid DNxHD alpha MOV from FFmpeg Samples ticket 3707
decodes all 101 pictures with the independently coded matte. The
separate-matte tests check color plane preservation and alpha
reconstruction. The decode-only speed table uses the 16 cases with
paired picture counts and sample comparisons.

## Reproduction

Use the named files from [FATE](https://fate-suite.ffmpeg.org/dnxhd/)
and the original MOV files from FFmpeg Samples tickets
[4876](https://samples.ffmpeg.org/ffmpeg-bugs/trac/ticket4876/),
[6318](https://samples.ffmpeg.org/ffmpeg-bugs/trac/ticket6318/) and
[8157](https://samples.ffmpeg.org/ffmpeg-bugs/trac/ticket8157/).

Generate the three sustained tests from the [Xiph collection](https://media.xiph.org/video/derf/)
with FFmpeg 6.1.1. Start at the first frame and use
`-filter_threads 1 -i INPUT -map 0:v:0 -c:v dnxhd -threads:v 1 -fflags +bitexact`
with these output options.

| Case | Xiph source | Frames | Filter | Encoder options |
| --- | --- | ---: | --- | --- |
| Aerial 1080p | `Chimera/Netflix_Aerial_4096x2160_60fps_10bit_420.y4m` | 150 | `scale=1920:1080,format=yuv422p10le` | `-profile:v dnxhr_hqx` |
| Blue Sky 1080p | `blue_sky_1080p25.y4m` | 90 | `format=yuv422p` | `-b:v 120M` |
| Ducks 720p | `ducks_take_off_422_720p50.y4m` | 120 | `format=yuv422p` | `-profile:v dnxhr_sq` |

Build `benchmarks/Mediana.MediaComparison/Operations` at the named
revision. Run `video-corpus-count INPUT 0` under CPU affinity. Run the
reference with the same affinity.

```sh
ffmpeg -nostdin -v error -xerror -threads 1 -i INPUT -map 0:v:0 \
  -c:v wrapped_avframe -threads:v 1 -fps_mode passthrough \
  -progress pipe:1 -nostats -f null -
```

For elementary inputs, pass `-f dnxhd -framerate 25` before FFmpeg's
`-i`. The benchmark registers the elementary reader with the same
explicit clock. For validation use `video-corpus INPUT HASHES 0` and
`video-corpus-yuv INPUT NATIVE_PIXELS 0`. Use FFmpeg's framehash muxer
with SHA-256, the original stream clock and passthrough cadence, then
repeat to native rawvideo for sample comparison. For the three 4:4:4
inputs, read the low bit of each 12-bit macroblock header according to
the scanline indices and the block structure in SMPTE ST 2019-1.
Convert only flagged blocks to GBR before comparing native samples.

[Process measurements](measurements.jsonl) · [Validation per case](output-details.jsonl)
· [Build information](metadata.json)
