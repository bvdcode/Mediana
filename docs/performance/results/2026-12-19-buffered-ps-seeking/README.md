# Time seeking in a buffered MPEG program stream

[Playback API](../../../playback.md#seek-within-a-download) · [Frame requests](seek.csv) · [Signal checks](validation.csv) · [Medians](measurements.csv) · [160 runs](runs.csv)

Mediana `69ba4d6b` returned the expected picture and time on **102 of 102** requests in both Release JIT and Native AOT. Each player had access to just under half of its input. The decoded pictures were byte-identical to those from the same requests on complete files. The maximum difference from FFmpeg was two levels on 8-bit YUV.

## What was available

Before this change, the indexed MPEG-PS reader required a known source length. The progressive player could rewind an active download, but a nonzero seek required an index. A fixed view now lets the indexed reader consume complete packets from the retained bytes without waiting for the producer. Repeated requests share that index. Including newer bytes requires opening and indexing a new view.

The four MPEG-1 inputs use the [same source hashes](../2026-12-15-playback-controls/inputs.csv) and [encoding commands](../2026-12-15-playback-controls/README.md) as the complete-file comparison. Each test retained `floor(length / 2) - 3` bytes, splitting a system packet. A fifth input was the FATE MPEG-2 program stream `mpeg2/matrixbench_mpeg2.lq1.mpg`, SHA-256 `85e49a80cd97b0c91a548ffa7ab980575d55c8e6e2c9148a1d7bd8c2ce9b77d1`.

- For each MPEG-1 file and selection mode, open one video-only player and request 120, 1050, 430, 655, 25, 1090, 550, 355, 830, 1100, 880 and 880 ms in that order. Use `AtOrAfter` for `next` and `PreviousRandomAccess` for `restart`. The JIT medians were 22.37–73.40 ms and 6.87–22.91 ms respectively per **12 requests including opening**.
- For MPEG-2, request 90, 150, 30, 110, 0 and 70 ms with `AtOrAfter`. The 716×236 stream returned picture numbers 3, 4, 1, 3, 0 and 2 at 25 fps relative to a 540 ms origin. All six concatenated YUV420P pictures hashed to `53abe5a721479ac8d3c26472c614b411dad3112b425397ade608711a5c42971e` in both builds and on both lengths. PSNR against FFmpeg was 67.63 dB.
- [PLMpegSharp](https://github.com/Justin113D/PLMpegSharp/blob/036a8acbd1ee684d11a1bafce15fbb26e1acbd94/PLMpegSharp/Player.cs) documents `Player(byte[])` for complete files. Given the same truncated MPEG-1 bytes, `SeekFrame` returned no picture for the 96 requests with player reuse. With a new player per request, it returned a picture on 30 of 96 requests in JIT. These are non-null returns regardless of time. The independent appendable `Demux` API returned a packet for the first of three requests (120, 1050, 430 ms) on each input. No relative seeking speed is reported because the outputs differ.

## Playing from the same bytes

For synchronized playback, both implementations returned the same counts. Pairs are Mediana / PLMpegSharp. The columns show wall and CPU time per play, managed allocations per play and peak resident memory for the process.

| Input | Runtime | Pictures | Samples per channel | Wall ms | CPU ms | Allocated MiB | Peak MiB |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 320x240.mpg | AOT | 20 | 41472 | 7.71 / 17.76 | 7.71 / 17.76 | 0.15 / 3.19 | 14.93 / 20.73 |
| 320x240.mpg | JIT | 20 | 41472 | 6.97 / 18.95 | 6.97 / 18.95 | 0.15 / 1.93 | 46.91 / 50.64 |
| 640x480.mpg | AOT | 20 | 41472 | 19.12 / 49.83 | 19.12 / 49.33 | 0.21 / 11.19 | 17.79 / 29.39 |
| 640x480.mpg | JIT | 20 | 41472 | 17.28 / 52.24 | 17.28 / 52.22 | 0.21 / 6.66 | 49.87 / 57.89 |
| motion-b.mpg | AOT | 24 | 38016 | 7.64 / 20.96 | 7.63 / 20.96 | 0.16 / 6.48 | 14.75 / 22.36 |
| motion-b.mpg | JIT | 24 | 38016 | 6.82 / 22.82 | 6.82 / 22.82 | 0.16 / 3.86 | 46.61 / 51.87 |
| motion.mpg | AOT | 20 | 38016 | 6.14 / 18.02 | 6.13 / 18.02 | 0.14 / 5.57 | 14.66 / 21.64 |
| motion.mpg | JIT | 20 | 38016 | 5.58 / 18.52 | 5.58 / 18.52 | 0.14 / 3.43 | 46.49 / 51.32 |

Mediana completed the eight playback workloads 2.30–3.35× faster. Output quality differed. Compared with FFmpeg, the Mediana video PSNR range was 67.76–73.82 dB and its maximum absolute PCM error was 0.00000108 or less. PLMpegSharp produced 42.19–66.75 dB and a peak PCM difference above 1.0 in this direct comparison. The test used the samples as delivered, without realignment, level adjustment or channel changes. The measurements cover warm playback of a short prefix. Cold startup and network throughput are separate questions.

## Reproduction

1. Use .NET SDK 11.0.101 on Linux x64, FFmpeg 6.1.1, and the PLMpegSharp revision linked above. The measurements used logical CPU 3 of an Intel Core i5-12450H, one visible processor, disabled JIT tiering and a separate linux-x64 Native AOT publish. Both clients used the same executable for each runtime.
2. Load the prefix and prepare the engine outside the timer. Append the bytes to an `AppendableByteSource` once. For each timed pass, open a new snapshot and player, perform the requests or playback, and dispose the leases. For the peer, open a new player over the same length byte array. Allocation totals exclude loading and storing the input. Process peaks include retained memory.
3. For `play`, use 60 ms audio lead. Advance the clock 35 times using a repeating sequence of 7, 19, 25, 8, 41, 15, 31, 2, 42, 10 and 33 ms. Add 60 ms to the final step for 785 ms total. Count every frame and sample per channel. Accumulate the first luma byte and the sum of the first left and right samples multiplied by 32768 and truncated. The guard checks repeatability within a client.
4. Run one untimed pass followed by five measured passes per process. Record elapsed time, process CPU and total managed allocation deltas divided by five. Record the first advance in the first timed pass separately. Take per-column medians of five shuffled rounds, rotating client order. `first_ms` is zero for frame requests.
5. Validate outside the timer. Decode complete inputs with FFmpeg using `-fps_mode passthrough -pix_fmt yuv420p -f rawvideo` and `-c:a mp2float` before input with `-f f32le` for audio. Use FFprobe frame timestamps and keyframe flags to select reference pictures. Compare visible planes in Y, U, V order and interleaved stereo PCM. In `validation.csv`, `full` is Mediana JIT with the complete original, `mediana` uses the fixed prefix and `peer` uses the PLMpegSharp byte-array player.
