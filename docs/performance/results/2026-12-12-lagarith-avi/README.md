# Lagarith decoding in AVI

[Performance index](../../README.md) · [Lagarith API](../../../lagarith.md)

Both Mediana builds and FFmpeg decoded each AVI to EOF and recorded SHA-256
of every native frame. Three repetitions on logical CPU 4 of an Intel
Core i5-12450H rotated the three processes. Mediana uses Linux x64 Release
Native AOT from .NET 11. FFmpeg 6.1.1 uses one decode and one raw-output
thread. Input and hash files use tmpfs. Peak RSS uses decimal MB.

| Input | Pictures | FFmpeg wall / CPU / RSS | Mediana before wall / CPU / RSS | Mediana after wall / CPU / RSS | AVI bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| FATE solid RGB24, 320×240 | 25 | 0.069 s / 0.065 s / 55.7 MB | 0.012 s / 0.012 s / 19.7 MB | 0.012 s / 0.011 s / 19.8 MB | 8,946 |
| FATE YUY2, 1024×768 | 1 | 0.079 s / 0.078 s / 56.7 MB | 0.029 s / 0.029 s / 21.4 MB | 0.029 s / 0.029 s / 21.4 MB | 538,872 |
| FATE YV12, 256×240 | 2 | 0.038 s / 0.037 s / 55.2 MB | 0.010 s / 0.010 s / 19.3 MB | 0.010 s / 0.010 s / 19.4 MB | 98,646 |
| FFmpeg Samples RGB24, 480×256 | 274 | 1.213 s / 1.202 s / 56.7 MB | 1.198 s / 1.198 s / 20.8 MB | 1.173 s / 1.173 s / 21.0 MB | 19,086,290 |
| FFmpeg Samples RGBA, 720×480 | 111 | 0.955 s / 0.954 s / 68.8 MB | 0.719 s / 0.719 s / 22.4 MB | 0.707 s / 0.704 s / 22.3 MB | 2,124,086 |
| FFmpeg Samples 4:2:2, 1920×1080 | 66 | 3.611 s / 3.610 s / 74.9 MB | 3.826 s / 3.593 s / 32.1 MB | 3.572 s / 3.533 s / 32.0 MB | 76,849,624 |

All 479 measured pictures match in native bytes, PTS and duration. The
two Mediana revisions produce identical framehash files. The separate
Ut Video control matches FFmpeg for all 52 pictures across 22 FATE inputs
after sharing the median calculation.

## AVI padding and holds

Compatible mode opens the original FATE file
`lagarith-1.3.27-black-frames-and-off-by-ones.avi` and warns about 128
trailing zero bytes. The three pictures match FFmpeg in pixels and PTS.
Mediana includes the empty chunks in each 25-tick picture hold.
FFmpeg's passthrough frame hashes report one tick per coded picture.
[Separate clock comparison](avi-padding-validation.json)

The shortened FATE RGB24 and RGBA copies claim RIFF extents beyond EOF.
The comparisons above use the corresponding complete FFmpeg Samples
originals. The shortened YV12 copy in FFmpeg Samples is also incomplete.
The FATE YV12 control is a complete AVI.

## CPU profile

Process CPU-clock sampling recorded a native instruction about every
1.1 ms. In the initial decoder, reading and refilling range symbols
accounted for 57.5% of samples on RGB24 and 64.5% on 1080p 4:2:2.
Median reconstruction accounted for 31.5% and 28.7%. The optimized
reader caches the outer cumulative thresholds, tests the zero-symbol
interval first and refills from a single word.

[Process measurements](measurements.jsonl) · [Per-run validation](validation.jsonl)
· [Input fingerprints and decoded output](output-details.jsonl)
· [Builds and run order](metadata.json) · [CPU samples](profile.json)

## Reproduction

Use the three named [FATE inputs](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/tests/fate/lossless-video.mak)
and the three full files in the [FFmpeg Samples Lagarith directory](https://samples.ffmpeg.org/V-codecs/lagarith/).
Verify the input SHA-256 values in the output details. Build the two
named revisions of `Mediana.OperationComparison` in Release Native AOT
and run `video-corpus INPUT.avi FRAMEHASHES 0`. For the reference, use
`ffmpeg -threads 1 -i INPUT.avi -map 0:v:0 -c:v rawvideo -threads:v 1
-pix_fmt PIX_FMT -fps_mode passthrough -enc_time_base TIME_BASE
-f framehash -hash sha256 FRAMEHASHES`, with the recorded native format
and AVI stream clock. Compare every frame hash and rational time.
