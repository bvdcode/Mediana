# Classic HuffYUV decoding in AVI

[Performance index](../../README.md) · [Decoder API](../../../huffyuv.md)

The comparison reads each AVI to EOF and records a SHA-256 digest for each
decoded picture. Linux x64 Native AOT Mediana and FFmpeg 6.1.1 ran three
paired repetitions on logical CPU 2 of an Intel Core i5-12450H. FFmpeg uses
one decoder and one raw-video output thread. Input and output use tmpfs.
The table reports medians of elapsed time, process CPU time and peak RSS.

| Input | Pictures | FFmpeg elapsed / CPU / RSS | Mediana elapsed / CPU / RSS | AVI bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| HuffYUV 1.x fixed-table YUV 4:2:2 | 42 | 0.049 s / 0.048 s / 55.7 MB | 0.020 s / 0.020 s / 19.5 MB | 927,744 |
| HuffYUV 1.x fixed-table RGB24 | 42 | 0.062 s / 0.061 s / 57.2 MB | 0.028 s / 0.028 s / 19.5 MB | 1,556,480 |
| HuffYUV 2.x YUV 4:2:2 gradient | 42 | 0.050 s / 0.049 s / 55.9 MB | 0.019 s / 0.019 s / 19.4 MB | 784,384 |
| HuffYUV 2.x YUV 4:2:2 field median, AVI repack | 126 | 0.381 s / 0.380 s / 57.4 MB | 0.319 s / 0.319 s / 20.7 MB | 13,020,008 |
| HuffYUV 2.x RGB24 left without decorrelation | 42 | 0.063 s / 0.062 s / 57.3 MB | 0.028 s / 0.027 s / 19.7 MB | 1,603,584 |
| HuffYUV 2.x RGB24 gradient | 42 | 0.061 s / 0.060 s / 57.2 MB | 0.027 s / 0.027 s / 19.4 MB | 1,144,832 |
| HuffYUV 2.x RGBA field gradient | 30 | 0.233 s / 0.231 s / 58.6 MB | 0.175 s / 0.175 s / 22.3 MB | 11,025,120 |
| HuffYUV 2.x YUV 4:2:2 gradient, generated 720p30 | 300 | 3.220 s / 3.219 s / 65.0 MB | 2.638 s / 2.635 s / 26.5 MB | 156,730,022 |

All 666 measured pictures match in sample hash, presentation timestamp and
duration. The coverage run compares 823 pictures across 16 inputs, including
the package test fixtures and original samples with all three predictors.
It also checks RGB24, RGB32 alpha and field-separated prediction. The FFmpeg
comparator writes RGB as RGBA and keeps YUV 4:2:2 planar.

The archived `huffyuv_sample.avi` declares a RIFF extent eight bytes beyond
EOF and the AVI reader rejects it structurally. The measured AVI uses its
compressed video packets after a stream copy. The original short or
inconsistent RIFF files `angels_480-huffyuvcompress.avi`,
`monika_huffyuv.avi` and `huffyuv.avi` are outside these comparisons.

[Individual measurements](measurements.jsonl) · [Per-run validation](validation.jsonl)
· [Coverage and decoded output](output-details.jsonl) · [Input digests and build](metadata.json)

## Reproduction

Get the named AVI samples from the [FFmpeg Samples HuffYUV directory](https://samples.ffmpeg.org/V-codecs/HuffYUV/).
For the field-median case, use
`ffmpeg -i huffyuv_sample.avi -map 0:v:0 -c copy -fflags +bitexact repacked.avi`.
The 720p30 case uses `testsrc2=size=1280x720:rate=30` with
`-frames:v 300 -c:v huffyuv -threads:v 1 -pix_fmt yuv422p -pred plane -fflags +bitexact`.
Confirm the input file digests in the manifest.

Build `Mediana.OperationComparison` in Release Native AOT and run
`video-corpus INPUT.avi FRAMEHASHES 0`. For the reference, use
`ffmpeg -threads 1 -i INPUT.avi -map 0:v:0 -fps_mode passthrough
-enc_time_base INPUT_TIME_BASE -c:v rawvideo -threads:v 1 -pix_fmt PIXEL_FORMAT
-f framehash -hash sha256 FRAMEHASHES`. Use the AVI stream time base and
`yuv422p` or `rgba` as listed in the output details. Compare each decoded
record and measure wall time, process CPU and peak RSS.
