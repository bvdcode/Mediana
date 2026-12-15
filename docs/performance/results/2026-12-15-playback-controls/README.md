# Clocked MPEG playback, frame selection and audio scheduling

[Playback API](../../../playback.md) · [216 main runs](runs.csv) · [Medians](measurements.csv) · [120 startup runs](startup-runs.csv) · [Startup medians](startup.csv) · [Signal checks](validation.csv) · [Seek results](seek.csv)

On four program streams, Mediana `818e84ad` processed 3.217 seconds of synchronized audio and video **2.57–3.52× faster** than [PLMpegSharp](https://github.com/Justin113D/PLMpegSharp/blob/036a8acbd1ee684d11a1bafce15fbb26e1acbd94/PLMpegSharp/Player.cs) in the warm JIT runs with a changing audio lead. The frame and sample counts matched. Signal accuracy differed. Ordinary IL and ReadyToRun still took longer to deliver the first clock step.

## Changing audio lead

Pairs are Mediana / PLMpegSharp. Each row includes the same pictures and samples per channel. Time and allocated memory are per play. RSS is the process peak.

| Input | Runtime | Pictures | Samples | Elapsed ms | CPU ms | Allocated MiB | Peak RSS MiB |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 320x240.mpg | JIT | 81 | 157824 | 23.74 / 60.99 | 23.69 / 60.87 | 0.37 / 5.74 | 46.35 / 49.20 |
| 640x480.mpg | JIT | 81 | 157824 | 60.50 / 170.29 | 60.38 / 169.97 | 0.49 / 20.45 | 48.68 / 55.19 |
| motion-b.mpg | JIT | 97 | 145152 | 20.88 / 72.92 | 20.82 / 72.77 | 0.35 / 11.96 | 46.26 / 50.42 |
| motion.mpg | JIT | 81 | 145152 | 16.70 / 58.72 | 16.65 / 58.60 | 0.32 / 10.45 | 46.11 / 50.40 |
| 320x240.mpg | AOT | 81 | 157824 | 25.18 / 58.54 | 25.13 / 58.42 | 0.37 / 10.65 | 14.83 / 21.04 |
| 640x480.mpg | AOT | 81 | 157824 | 63.80 / 160.68 | 63.68 / 160.03 | 0.49 / 38.05 | 17.07 / 26.36 |
| motion-b.mpg | AOT | 97 | 145152 | 22.84 / 66.96 | 22.79 / 66.83 | 0.35 / 21.93 | 14.82 / 21.45 |
| motion.mpg | AOT | 81 | 145152 | 18.41 / 53.17 | 18.37 / 53.03 | 0.32 / 18.65 | 14.61 / 21.48 |

## Fixed audio lead before and after

The previous build `80e4c9c7` supports a fixed lead. Both Mediana builds used 60 ms here and delivered identical YUV and PCM on all four inputs. The table shows warm JIT medians. The changing lead run also ended on the same data.

| Input | Previous ms | Current ms | Change | Previous / current allocated bytes |
| --- | ---: | ---: | ---: | ---: |
| 320x240.mpg | 23.35 | 24.02 | +2.9% | 390768 / 390768 |
| 640x480.mpg | 58.63 | 59.93 | +2.2% | 515768 / 515768 |
| motion-b.mpg | 20.76 | 21.58 | +3.9% | 370024 / 370024 |
| motion.mpg | 16.86 | 16.81 | -0.3% | 332584 / 332584 |

A separate [80-process check](paired.csv) used one identical driver binary for the fixed-lead operation and alternated the execution order of the two Mediana builds. Each input has ten pairs with three timed plays per process. The first series used separate driver builds to include the new calls. Small differences between the series are sensitive to run order and compilation.

| Input | Previous / current ms | Previous / current CPU ms | Elapsed change |
| --- | ---: | ---: | ---: |
| 320x240.mpg | 22.85 / 23.31 | 22.80 / 23.24 | +2.0% |
| 640x480.mpg | 58.39 / 58.88 | 58.26 / 58.77 | +0.8% |
| motion-b.mpg | 20.84 / 20.93 | 20.79 / 20.89 | +0.4% |
| motion.mpg | 16.37 / 16.72 | 16.33 / 16.68 | +2.2% |

## Cold opening and first clock step

Each pair is Mediana / PLMpegSharp in milliseconds. Both sides use the same deployment mode. The first step includes opening the input and delivering the first 7 ms with 60 ms of audio queued ahead. These are medians of five fresh processes per cell.

| Input | JIT | ReadyToRun | Native AOT |
| --- | ---: | ---: | ---: |
| 320x240.mpg | 74.22 / 29.84 | 23.90 / 4.87 | 1.30 / 1.94 |
| 640x480.mpg | 77.43 / 51.78 | 26.25 / 8.69 | 2.71 / 4.97 |
| motion-b.mpg | 73.36 / 29.61 | 24.02 / 5.47 | 1.32 / 2.08 |
| motion.mpg | 72.74 / 29.40 | 23.69 / 5.25 | 1.21 / 1.95 |

## Frame selection

Each run opens the input once per selection mode and issues 24 requests. Mediana returned the expected frame and timestamp for **192 of 192** requests in each deployment mode. PLMpegSharp returned a frame for 4 of 192 calls to `SeekFrame` with player reuse and 68 of 192 calls when reopening for each request. These counts include every non-null return, even with a different timestamp. The seek timings below cover Mediana alone because the workloads yielded different output counts.

Positions in milliseconds, in request order, were 1167, 2853, 916, 3106, 460, 2279, 120, 1859, 2999, 3401, 1723, 651, 2401, 27, 2330, 1394, 889, 3573, 1621, 2261, 3408, 153, 1001 and 1001. The `next` operation uses `AtOrAfter` or `seekExact=true`. The `restart` operation uses `PreviousRandomAccess` or `seekExact=false`. Each position is relative to the first presentation of the video-only timeline. The video-only player returns an owned frame in Mediana. The timing includes opening and all 24 requests.

| Input | Next, JIT ms | Restart, JIT ms | Next, AOT ms | Restart, AOT ms |
| --- | ---: | ---: | ---: | ---: |
| 320x240.mpg | 50.84 | 16.31 | 54.84 | 17.65 |
| 640x480.mpg | 140.70 | 41.49 | 153.11 | 45.01 |
| motion-b.mpg | 48.62 | 12.41 | 53.72 | 14.33 |
| motion.mpg | 46.83 | 10.83 | 52.97 | 12.43 |

## Signal checks against FFmpeg

The following pairs are Mediana / PLMpegSharp from the JIT runs with a changing audio lead. PSNR uses all visible 8-bit YUV values. Audio SNR is computed directly on interleaved float PCM. The large audio discrepancy is present in the returned samples. These values are comparisons to a decoder output, not perceptual scores. The [raw checks](validation.csv) also cover per-mode hashes, peaks and seek PSNR. Mediana produced identical bytes under JIT, ReadyToRun and Native AOT.

| Input | Video PSNR dB | Audio SNR dB |
| --- | ---: | ---: |
| 320x240.mpg | 71.12 / 42.25 | 125.15 / -3.50 |
| 640x480.mpg | 73.74 / 43.47 | 125.15 / -3.50 |
| motion-b.mpg | 69.49 / 59.12 | 115.96 / -3.47 |
| motion.mpg | 69.41 / 67.04 | 115.96 / -3.47 |

## Inputs and reproduction

Inputs are MPEG-PS files with MPEG-1 Video and stereo MP2. FFmpeg 6.1.1 built the inputs. The motion source has 150 frames at 1280×720, 30 fps, YUV420P. The source and multiplexed stream digests are in [inputs.csv](inputs.csv). The two test patterns use only FFmpeg generators. Set `scene` to the matching Y4M clip to reproduce the motion runs.

```bash
for size in 320x240 640x480; do
    ffmpeg -f lavfi -i "testsrc2=size=$size:rate=25" \
        -f lavfi -i 'aevalsrc=0.4*sin(1320*t)|0.7*sin(2600*t):sample_rate=48000' -t 4 \
        -c:v mpeg1video -g 12 -bf 2 -q:v 5 -threads 1 -c:a mp2 -b:a 192k -f mpeg "$size.mpg"
done

for config in "motion 25 0" "motion-b 30000/1001 2"; do
    read -r name fps b <<< "$config"
    ffmpeg -i "$scene" -stream_loop -1 -i tests/Mediana.Tests/Data/Flac/mono-speech.flac -t 4 \
        -vf "scale=512:288,fps=$fps" -c:v mpeg1video -threads 1 -bf "$b" -g 15 -q:v 3 \
        -ar 44100 -ac 2 -c:a mp2 -b:a 192k -f mpeg "$name.mpg"
done
```

- Linux x64, Intel Core i5-12450H, SDK 11.0.100, .NET 11.0.0 Release. One process at a time on logical CPU 3, `DOTNET_PROCESSOR_COUNT=1`. Compile [PLMpegSharp 036a8acb](https://github.com/Justin113D/PLMpegSharp/tree/036a8acbd1ee684d11a1bafce15fbb26e1acbd94/PLMpegSharp) from source in the same executable. Use the default project settings for Mediana. The compared PLMpegSharp player takes a byte array. Mediana uses a `RandomAccessStreamByteSource` over a `MemoryStream` and `OpenPlaybackAsync` with the MPEG-PS reader, MPEG-1 Video and Layer II decoder factories.
- Read each file into memory and build the engine before timing. Include creating the player, indexing, decoding, dispatch, clock changes and disposal. Exclude file I/O, process launch, rendering and audio hardware. The guard accumulates a luma byte from each picture and the first left and right PCM values added together, multiplied by 32,768 and truncated. It is a check on repeated runs within one implementation.
- Use 151 advances. Repeat the sequence of 7, 19, 25, 8, 41, 15, 31, 2, 42, 10 and 33 ms and add 40 ms to the last advance. Both libraries consume 3.217 seconds of application time. Use `AdvanceAsync` and `Player.Decode` with both callbacks enabled. The fixed lead is 60 ms. In the variable case, set the lead every 25 advances starting at zero, cycling through 60, 95, −15, 120, 0 and −50 ms. Compare total picture and sample counts for every pair. The first step includes returning from the first advance.
- For warm timings, disable tiering and do one untimed pass followed by three timed passes with new players. Divide elapsed time, CPU and allocations by three. Each seek pass opens a fresh video-only player once, then requests the 24 positions above in order. Cold timings use one pass with normal runtime settings. Compare Release IL, framework-dependent `PublishReadyToRun=true` and `PublishAot=true` on linux-x64. Use three shuffled rounds for the main series and five new rounds for the separate startup comparison. Take the median per metric across processes. The CSV first-step field is zero when there are no clock advances.
- Read elapsed time using Stopwatch, process CPU using TotalProcessorTime, allocations using GC.GetTotalAllocatedBytes and peak resident memory using PeakWorkingSet64. RSS includes the runtime, input and warm-up. Allocations exclude pools retained from warm-up. The reported values do not characterize a persistent network stream or output device.
- Validate outside the timers. Use FFmpeg with `-fps_mode passthrough -pix_fmt yuv420p -f rawvideo` and separately `-c:a mp2float` before input and `-f f32le` for output. Compare all visible Y, U and V bytes and both PCM channels in sample order without fitting amplitude or polarity. For the constant-rate seek cases, use the video start PTS, encoded frame rate and FFprobe's decoded key flags and available timestamps. Include the repeat at the end of the sequence. Compare all selected pixels, presentation timestamps and frame counts, including B pictures.

The regression suite also covers [audio continuity and owned picture lifetime](../../../../tests/Mediana.Tests/PlaybackFrameTests.cs), [edited MP4 with variable cadence](../../../../tests/Mediana.Tests/VideoEditAlignmentTests.cs), [track changes and sub-tick positions](../../../../tests/Mediana.Tests/PlaybackVideoSelectionTests.cs) and [audio scheduling across repeats](../../../../tests/Mediana.Tests/PlaybackTimingTests.cs).
