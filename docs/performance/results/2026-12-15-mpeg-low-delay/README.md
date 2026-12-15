# MPEG video without B pictures

[API](../../../video-guide.md#reducing-mpeg-1-and-mpeg-2-video-latency) · [Inputs](inputs.csv) · [800 runs](runs.csv) · [Medians](measurements.csv) · [76 validation runs](validation.csv)

Across seven MPEG-1 and MPEG-2 elementary streams without B pictures, **time for one picture fell by about 30% at the median** on both JIT and Native AOT. The decoder can present an I or P picture as soon as it is complete and keep a single reference for prediction. It still needs both fields of a field-coded frame. Fragmented input requires enough data to find a picture boundary.

For these seven streams, median managed allocations fell by **41%** for one picture and **16%** for 48 pictures. Process peak memory changed little. Full decoding time was within 2% of the previous build by median in each runtime. The improvement is concentrated at startup. Across four B-picture controls, full-stream changes ranged from 2.3% faster to 6.5% slower. The largest slowdown was on JIT. The corresponding Native AOT controls stayed within 2.1%.

## First picture

Median wall time in milliseconds for opening, returning the first picture and disposing the session after warmup. Bytes read use 2 KiB input boundaries. Previous is Mediana `a08fed44`. Current is `80d7f291` with immediate delivery. The last row uses the MPEG-2 flag with default options. PLMpegSharp uses `NoDelay` and handles MPEG-1 video. All four comparable inputs reached their first picture at the same byte count with immediate delivery.

| Input | Mediana bytes before → after | JIT before | JIT after | JIT PLMpegSharp | AOT before | AOT after | AOT PLMpegSharp |
|---|---:|---:|---:|---:|---:|---:|---:|
| camera-b0.m1v | 6,144 → 4,096 | 0.583 | 0.406 | 0.963 | 0.634 | 0.449 | 0.963 |
| camera-b0.m2v | 6,144 → 4,096 | 1.124 | 0.814 | — | 1.085 | 0.865 | — |
| intra.m1v | 10,240 → 6,144 | 0.281 | 0.156 | 0.361 | 0.316 | 0.164 | 0.365 |
| large.m1v | 38,912 → 24,576 | 1.977 | 1.116 | 2.791 | 2.096 | 1.249 | 2.753 |
| pattern-b0.m1v | 16,384 → 10,240 | 0.71 | 0.416 | 1.0 | 0.764 | 0.456 | 0.995 |
| pattern-b0.m2v | 16,384 → 12,288 | 0.898 | 0.635 | — | 0.934 | 0.651 | — |
| signaled.m2v | 16,384 → 12,288 | 0.926 | 0.658 | — | 0.943 | 0.654 | — |

## Matched picture counts

Each entry gives **wall ms / CPU ms / managed KiB per operation / process peak MiB**. Use immediate delivery for the inputs above. The B-picture controls use normal presentation order. Both MPEG-1 B-picture comparisons stop after the same 47 pictures. Other rows cover 48 pictures and EOF.

Across the four complete MPEG-1 inputs without B pictures, the median ratios of PLMpegSharp time to Mediana time were 2.39× JIT and 2.19× AOT for one picture, 2.77× JIT and 2.36× AOT for the whole stream. All four comparisons used immediate delivery on both sides. Median CPU ratios for the full pass were 2.77× JIT and 2.36× AOT.

| Input | Runtime | Pictures | Mediana | PLMpegSharp |
|---|---|---:|---:|---:|
| camera-b0.m1v | JIT | 48 | 7.436 / 7.439 / 566.3 / 45.8 | 28.109 / 28.097 / 6320.1 / 49.2 |
| camera-b0.m1v | AOT | 48 | 7.937 / 7.917 / 566.2 / 13.9 | 24.258 / 24.259 / 11082.0 / 20.4 |
| camera-b0.m2v | JIT | 48 | 12.081 / 12.083 / 572.1 / 45.6 | — |
| camera-b0.m2v | AOT | 48 | 12.944 / 12.945 / 572.1 / 14.0 | — |
| camera-b2.m1v | JIT | 47 | 8.109 / 8.111 / 789.0 / 46.3 | 31.052 / 31.047 / 6480.8 / 49.2 |
| camera-b2.m1v | AOT | 47 | 8.928 / 8.904 / 789.0 / 14.6 | 26.706 / 26.709 / 11484.2 / 20.4 |
| camera-b2.m2v | JIT | 48 | 12.723 / 12.725 / 803.9 / 46.2 | — |
| camera-b2.m2v | AOT | 48 | 13.4 / 13.4 / 803.9 / 14.6 | — |
| intra.m1v | JIT | 48 | 6.434 / 6.436 / 361.0 / 44.6 | 14.991 / 14.993 / 1548.3 / 45.7 |
| intra.m1v | AOT | 48 | 7.144 / 7.133 / 361.0 / 13.3 | 15.622 / 15.623 / 2630.8 / 18.4 |
| large.m1v | JIT | 48 | 34.365 / 34.368 / 1828.9 / 49.2 | 97.324 / 97.326 / 12249.6 / 52.7 |
| large.m1v | AOT | 48 | 36.51 / 36.511 / 1828.9 / 17.6 | 90.874 / 90.877 / 22409.6 / 22.0 |
| pattern-b0.m1v | JIT | 48 | 11.366 / 11.368 / 606.2 / 45.8 | 30.731 / 30.722 / 3378.7 / 48.0 |
| pattern-b0.m1v | AOT | 48 | 12.673 / 12.674 / 606.1 / 14.1 | 28.248 / 28.25 / 6143.9 / 19.0 |
| pattern-b0.m2v | JIT | 48 | 12.928 / 12.927 / 623.2 / 45.6 | — |
| pattern-b0.m2v | AOT | 48 | 13.723 / 13.724 / 623.2 / 14.1 | — |
| pattern-b2.m1v | JIT | 47 | 12.577 / 12.573 / 740.6 / 46.1 | 32.386 / 32.389 / 3583.0 / 47.9 |
| pattern-b2.m1v | AOT | 47 | 13.892 / 13.893 / 740.6 / 14.5 | 30.555 / 30.557 / 6537.9 / 18.8 |
| pattern-b2.m2v | JIT | 48 | 14.148 / 14.15 / 749.9 / 46.1 | — |
| pattern-b2.m2v | AOT | 48 | 14.709 / 14.71 / 749.9 / 14.5 | — |
| signaled.m2v | JIT | 48 | 13.092 / 13.095 / 623.2 / 45.5 | — |
| signaled.m2v | AOT | 48 | 13.65 / 13.634 / 623.2 / 14.2 | — |

### Follow-up on B pictures

The short JIT runs on `camera-b2.m1v` showed a 6.5% increase in elapsed time. A [longer paired comparison](paired.csv) gave a 2.05% increase on the same input. Each pair runs both revisions, alternating order across 12 rounds. Each process warms up once and then decodes 12 complete streams including EOF. The table shows the median of the percentage changes within each pair. Negative values mean less time. The effect varied by input and did not establish a consistent throughput improvement. Median allocation counts were unchanged on all four files.

| JIT control | Wall time change | CPU time change |
|---|---:|---:|
| camera-b2.m1v | +2.05% | +2.07% |
| camera-b2.m2v | -2.18% | -2.19% |
| pattern-b2.m1v | -1.01% | -1.02% |
| pattern-b2.m2v | +2.39% | +2.38% |

## Picture order and validation

The [MPEG-2 sequence extension](https://www.itu.int/rec/T-REC-H.262-200002-S/en) specifies the `low_delay` flag in §6.3.5. The decoder can use it to rule out B pictures. An unmarked stream needs a producer guarantee to skip reordering. For comparison see [FFmpeg 6.1.1 output selection](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/mpeg12dec.c#L2004) and [PLMpegSharp NoDelay](https://github.com/Justin113D/PLMpegSharp/blob/036a8acbd1ee684d11a1bafce15fbb26e1acbd94/PLMpegSharp/VideoDecoder.cs#L108).

All 528 Mediana pictures across the 11 streams had byte-identical YUV before and after the change, including all four B-picture controls. Validation covered both JIT and Native AOT. FFmpeg 6.1.1 also produced 48 pictures per input. The largest absolute error relative to FFmpeg was 3 on an 8-bit component. YUV PSNR ranged from 68.24 to 90.70 dB across all three planes.

For each frame, compare presentation time against the sum of earlier FFprobe frame durations in the stream time base, starting at zero. The coded sequence rate also matched every frame duration. All Mediana timestamps matched exactly. On the camera elementary streams FFprobe's aggregate `avg_frame_rate` reported 25 while individual pictures lasted 40,040 ticks at 1,200,000 Hz. The resulting rate is 30,000/1,001. The comparison uses those individual durations. The maximum timestamp deviation observed for PLMpegSharp was under 1.6 microseconds on these clips.

The two MPEG-1 B-picture inputs each yielded 47 pictures from PLMpegSharp through EOF. Compare the first 47 frames on each side for these files. The full EOF runs remain in the CSV. Against the corresponding FFmpeg output, the two PLMpegSharp prefixes reached 61.69 and 42.59 dB. On the other MPEG-1 streams its output matched between normal and immediate modes with PSNR between 55.79 and 83.60 dB. PSNR compares the same number of visible samples in presentation order. Decoder outputs can differ even when the counts agree.

## Reproduction

1. Use FFmpeg 6.1.1. For each of `mpeg1video` and `mpeg2video`, encode 48 frames with `-threads 1 -q:v 4 -g 12` and either `-bf 0` or `-bf 2`. Use `-f mpeg2video` for the raw video output of both encoders. The pattern source is `-f lavfi -i testsrc2=size=320x240:rate=25`. The camera input is the [1280×720 Y4M source](../2026-12-15-playback-controls/inputs.csv) with `-vf scale=512:288,fps=30000/1001`.
2. For `large.m1v` increase the MPEG-1 testsrc2 size to 640×480 with no B pictures. For `intra.m1v` use MPEG-1 with `testsrc=size=160x128:rate=25`, `-pix_fmt yuv420p -bf 0 -g 1`. For `signaled.m2v` add `-flags +low_delay` to the MPEG-2 pattern with zero B pictures. Check the [input hashes and picture types](inputs.csv).
3. Use Linux x64 on an Intel Core i5-12450H with .NET SDK 11.0.100 and runtime 11.0.0. Compile PLMpegSharp source revision `036a8acbd1ee684d11a1bafce15fbb26e1acbd94` and both clients into the same test executable. Build Mediana `a08fed44` and `80d7f291` in Release and publish both with Native AOT for linux-x64. Pin one process at a time to logical CPU 3 with `DOTNET_TieredCompilation=0` and `DOTNET_PROCESSOR_COUNT=1`.
4. Reopen a cached local file per operation. Cap each read at the next 2,048-byte boundary. Use an unknown-length sequential source for Mediana and `DataBuffer.CreateWithFile` for PLMpegSharp. Use the same file stream implementation and count bytes returned by the underlying reads. Mediana registers both elementary readers and video decoder factories before timing and uses `OpenVideoAsync` and `ReadFrameAsync`. PLMpegSharp calls `VideoDecoder.Decode` directly. Sum the first luma sample of each picture. For immediate delivery set `AssumeNoBFrames` or `NoDelay` only when the encoder excludes B pictures. Leave the Mediana option off for the signaled input.
5. Warm up once in each process. Time 28 operations for one picture, two for the full stream or 47-picture prefix. Randomize workload order and rotate client order for five rounds. Wall time covers file open through disposal. Divide stopwatch, process CPU time and total managed allocation deltas by operation count. `first_ms` starts after file opening and ends at the first luma sample. Peak RSS is the process high-water mark including warmup and runtime. Report medians by column.
6. In separate validation runs use `ffmpeg -i input -map 0:v:0 -fps_mode passthrough -pix_fmt yuv420p -f rawvideo ref.yuv` and `ffprobe -show_entries stream=time_base,width,height:frame=pict_type,duration -of json input`. Compare each client's planar output and hashes. None of these measurements includes audio, network delay, color conversion or rendering.
