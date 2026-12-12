# FFVHUFF decoding in AVI

[Performance index](../../README.md) · [FFVHUFF API](../../../huffyuv.md#ffvhuff-decoding)

Both Mediana builds and FFmpeg decoded every picture to EOF. Timed
processes discarded decoded pictures. A separate pass compared
SHA-256 digests of the native pixels, exact rational PTS and duration
for every picture. Three timed repetitions rotated process order on
logical CPU 4 of an Intel Core i5-12450H. The Mediana executables use
.NET 11 Linux x64 Release Native AOT. FFmpeg 6.1.1 uses one decode
thread and one output thread. Inputs and validation files use tmpfs.
Peak RSS uses decimal MB.

| Source and layout | Pictures | FFmpeg wall / CPU / RSS | Mediana before wall / CPU / RSS | Mediana after wall / CPU / RSS | Input bytes | Decoded bytes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| FATE readvitc original, interleaved 8-bit 4:2:0, 720×608 | 5 | 0.041 s / 0.041 s / 57.1 MB | 0.020 s / 0.020 s / 19.0 MB | 0.020 s / 0.020 s / 19.0 MB | 1,389,524 | 3,283,200 |
| Xiph Foreman, interleaved 8-bit 4:2:0, 352×288 | 300 | 0.281 s / 0.281 s / 56.5 MB | 0.503 s / 0.503 s / 19.0 MB | 0.376 s / 0.376 s / 19.0 MB | 21,817,142 | 45,619,200 |
| Xiph Akiyo, planar 8-bit GBR, 352×288 | 150 | 0.184 s / 0.183 s / 56.5 MB | 0.243 s / 0.243 s / 19.0 MB | 0.205 s / 0.204 s / 19.0 MB | 21,467,490 | 45,619,200 |
| Xiph Ducks Take Off, planar 10-bit 4:2:2, 1280×720 | 125 | 1.559 s / 1.558 s / 77.4 MB | 2.574 s / 2.573 s / 32.1 MB | 1.553 s / 1.553 s / 32.2 MB | 258,436,096 | 460,800,000 |
| Xiph Chimera Aerial, planar 10-bit 4:2:0, 1920×1080 | 150 | 3.245 s / 3.239 s / 83.8 MB | 3.929 s / 3.928 s / 40.9 MB | 2.488 s / 2.487 s / 34.7 MB | 356,891,828 | 933,120,000 |

All 730 measured pictures match in native bytes, PTS and duration.
The two Mediana builds produce identical framehash files. The fixture
validation covers 72 further FFVHUFF pictures in 24 AVI and Matroska
inputs, plus nine classic HuffYUV controls. It includes picture tables,
field-separated prediction, 4:1:0, alpha and 16-bit samples.
The shared managed and Native AOT tests also verify seeking out of order
and releasing each buffer. FFVHUFF encoding has its own planned row.

## CPU profile

Process CPU-clock sampling on logical CPU 0 at about 1.1 ms per sample
identified long Huffman-code lookup in 37.9% of initial Ducks samples
and legacy median prediction in 60.3% of initial Foreman samples.
After the changes these routines account for 17.6% and 42.9% of their
respective samples. The planar decoder uses a 12-bit prefix table, finds
long codes by canonical range and reconstructs each sample directly as
it reads the residual. The interleaved decoder uses the shared median
predictor. CPU time fell by 40% on Ducks, 37% on Aerial and 25% on
Foreman. Foreman still uses 34% more CPU than FFmpeg.

[Decode timings](measurements.jsonl) · [Input and frame validation](validation.jsonl)
· [Input formats and fingerprints](output-details.jsonl) · [Fixture validation](fixtures-validation.jsonl)
· [Builds and run order](metadata.json)
· [CPU samples](profile.json)

## Reproduction

Use the original [FATE readvitc sample](https://fate-suite.ffmpeg.org/filter/sample-vitc.avi)
and the following [Xiph test sequences](https://media.xiph.org/video/derf/).
Encode from the start with FFmpeg 6.1.1. Set `-filter_threads 1` before
`-i` and use `-map 0:v:0 -c:v ffvhuff -threads:v 1 -fflags +bitexact`.
Use the settings in each row before the AVI output path.

| AVI basename | Xiph input | Frames | Video filter | Prediction / context |
| --- | --- | ---: | --- | --- |
| foreman-cif-420 | foreman_cif.y4m | 300 | source format | `-pred median -context 1` |
| akiyo-cif-gbr | akiyo_cif.y4m | 150 | `format=gbrp` | `-pred plane -context 1` |
| ducks-720p-422-10 | ducks_take_off_422_720p50.y4m | 125 | `format=yuv422p10le` | `-pred plane -context 0` |
| aerial-1080p-420-10 | Chimera/Netflix_Aerial_4096x2160_60fps_10bit_420.y4m | 150 | `scale=1920:1080,format=yuv420p10le` | `-pred median -context 1` |

Verify the encoded inputs against the recorded SHA-256 values. Build
`benchmarks/Mediana.MediaComparison/Operations` in Linux x64 Release
Native AOT at each revision in the build record. Pin each timing command
to the same logical CPU. Use `video-corpus-count INPUT.avi 0` for
Mediana and the following for FFmpeg.

```sh
ffmpeg -nostdin -v error -xerror -threads 1 -i INPUT.avi -map 0:v:0 \
  -c:v wrapped_avframe -threads:v 1 -fps_mode passthrough \
  -progress pipe:1 -nostats -f null -
```

Measure process elapsed time, user plus system CPU time and peak RSS.
Validate both Mediana builds with `video-corpus INPUT.avi FRAMEHASHES 0`.
Use the following reference command with the native pixel format and
track clock recorded in the validation results.

```sh
ffmpeg -nostdin -v error -xerror -threads 1 -i INPUT.avi -map 0:v:0 \
  -c:v rawvideo -pix_fmt PIX_FMT -threads:v 1 -fps_mode passthrough \
  -enc_time_base TIME_BASE -f framehash -hash sha256 FRAMEHASHES
```
