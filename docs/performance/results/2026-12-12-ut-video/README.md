# Classic Ut Video decoding in AVI

[Performance index](../../README.md) · [Ut Video API](../../../ut-video.md)

The decoder verifies full-plane and band extents, then reconstructs frames
directly into native planar storage. Ut Video and HuffYUV share their
word-swapped bit reader and byte Huffman lookup.

All 22 original Ut Video AVI inputs in FATE decoded through EOF. The 52
pictures match FFmpeg in native sample hashes, presentation timestamps and
durations. The set covers 4:2:0, 4:2:2, 4:4:4, RGB, RGBA, progressive and
field prediction, all four predictors and single-symbol tables.

The HuffYUV control covers 368 decoded pictures across ten
original AVI inputs. All native sample hashes and timings match FFmpeg.

## Complete file comparisons

All three processes read the same AVI file to EOF and produce one SHA-256
record per native frame. Both Mediana builds are Linux x64 Release Native AOT.
Three runs on logical CPU 4 of an Intel Core i5-12450H rotate the engine order.
FFmpeg 6.1.1 uses one decoder thread and one raw-video output thread.
Input and digest files use tmpfs. Peak RSS uses decimal MB.

| Input | Pictures | FFmpeg wall / CPU / RSS | Mediana before wall / CPU / RSS | Mediana after wall / CPU / RSS | AVI bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Xiph Aerial 720p30 4:2:0, left | 180 | 1.415 s / 1.415 s / 66.3 MB | 1.232 s / 1.232 s / 25.6 MB | 1.133 s / 1.132 s / 25.7 MB | 142,528,748 |
| Xiph Dancers 540p24 4:2:2, median | 144 | 0.896 s / 0.896 s / 60.1 MB | 1.746 s / 1.745 s / 22.4 MB | 0.894 s / 0.894 s / 22.4 MB | 49,759,324 |
| FATE 640×480 RGBA, left | 5 | 0.054 s / 0.054 s / 58.9 MB | 0.030 s / 0.030 s / 20.7 MB | 0.024 s / 0.023 s / 20.6 MB | 875,428 |
| FATE 640×480 4:2:2, median | 4 | 0.043 s / 0.042 s / 56.4 MB | 0.019 s / 0.019 s / 19.9 MB | 0.021 s / 0.020 s / 20.1 MB | 410,420 |
| FATE 64×48 BT.709 4:2:0, field median | 1 | 0.030 s / 0.030 s / 54.8 MB | 0.007 s / 0.006 s / 19.2 MB | 0.006 s / 0.006 s / 19.3 MB | 9,720 |
| FATE 1024×768 RGBA, single-symbol planes | 1 | 0.041 s / 0.041 s / 56.9 MB | 0.010 s / 0.009 s / 22.2 MB | 0.009 s / 0.009 s / 22.3 MB | 9,360 |

All 335 measured frames match FFmpeg in native sample hashes and timing.
Mediana emits byte-identical framehash files before and after optimization.

## CPU profile

Process CPU-clock sampling captured an instruction pointer about every
1.1 ms during separate full decodes of the two Xiph inputs on logical CPU 2. On the
baseline, entropy decoding represented 75.1% of samples on Aerial and
median reconstruction represented 66.5% on Dancers. The optimized reader
consumes two short Huffman codes when both fit in its existing lookahead.
The median predictor uses bounded integer arithmetic for clipping, which
avoids data-dependent branches in the per-sample recurrence.

[Individual timings](measurements.jsonl) · [Per-run validation](validation.jsonl)
· [Input digests and output proof](output-details.jsonl) · [Builds](metadata.json)
· [CPU samples](profile.json)

## Reproduction

Get the AVI files from FFmpeg FATE's `utvideo` directory. Prepare Xiph
Aerial and Dancers from the [Xiph Chimera sources](https://media.xiph.org/video/derf/).
Use the first 180 output pictures of Aerial with
`crop=3840:2160,scale=1280:720:flags=area,fps=30,format=yuv420p`.
Use the first 144 output pictures of Dancers with
`crop=3840:2160,scale=960:540:flags=area,fps=24,format=yuv422p`.
Create each AVI with FFmpeg 6.1.1, `-filter_threads 3 -c:v utvideo -slices 4
-threads:v 1 -fflags +bitexact`, using `-pred left` on Aerial and
`-pred median` on Dancers. Verify the input file digests in the output details.

Build the recorded revisions with `dotnet publish` for `linux-x64` and
run `Mediana.OperationComparison video-corpus INPUT.avi FRAMEHASHES 0`.
For FFmpeg, use `-threads 1 -i INPUT.avi -map 0:v:0 -c:v rawvideo
-threads:v 1 -pix_fmt PIX_FMT -fps_mode passthrough -enc_time_base TIME_BASE
-f framehash -hash sha256 FRAMEHASHES`. Use the recorded native pixel layout
and the AVI stream time base. Compare every frame hash and rational clock
and measure process CPU, elapsed time and peak RSS.
