# Replaying a growing MPEG program stream

[Playback API](../../../playback.md#replay-a-download) · [720 runs](runs.csv) · [Medians](measurements.csv) · [48 playback checks](validation.csv) · [Sequential reading from files](../2026-12-15-pes-reads/README.md)

With a partial download and two rewinds, Mediana finished sooner in all 24 combinations of input, write size and runtime. Median ratios of PLMpegSharp time to Mediana time were **3.18× on JIT** and **3.05× on Native AOT**. Giving PLMpegSharp the final size in advance reduced the ratios to **2.20×** and **2.17×**. This measures buffered packet inspection after warmup. Reading a file once has [different costs](../2026-12-15-pes-reads/README.md#isolating-short-reads).

## Packet inspection with 4 KiB writes

Each entry gives **wall time / CPU time** in microseconds per operation. Previous is Mediana `556479df`, current is `57241d52`. The last column gives PLMpegSharp the final file size in advance.

| Input | Runtime | Previous | Current | PLMpegSharp | Pre-sized |
|---|---|---:|---:|---:|---:|
| 320x240.mpg | JIT | 106.1 / 106.2 | 101.7 / 101.7 | 388.8 / 388.3 | 237.5 / 237.1 |
| 640x480.mpg | JIT | 387.5 / 387.6 | 237.0 / 237.1 | 806.0 / 806.1 | 534.3 / 534.1 |
| motion-b.mpg | JIT | 60.2 / 60.3 | 57.4 / 57.4 | 190.4 / 189.9 | 126.4 / 126.4 |
| motion.mpg | JIT | 53.7 / 53.7 | 50.9 / 50.9 | 122.4 / 121.9 | 111.4 / 111.4 |
| 320x240.mpg | AOT | 104.3 / 104.1 | 101.3 / 100.6 | 369.4 / 367.5 | 229.1 / 228.4 |
| 640x480.mpg | AOT | 358.5 / 357.1 | 233.7 / 233.7 | 858.2 / 851.7 | 518.1 / 516.5 |
| motion-b.mpg | AOT | 58.7 / 58.7 | 57.8 / 57.6 | 182.7 / 181.9 | 124.6 / 123.9 |
| motion.mpg | AOT | 52.2 / 52.0 | 50.5 / 50.2 | 147.2 / 146.5 | 109.6 / 108.7 |

The smallest writes reduced the lead. At 137 bytes per write the wall-time ratios against the pre-sized client ranged from 1.17× to 1.29×. At 32 KiB they ranged from 2.16× to 2.39×.

## Memory with 4 KiB writes

Each entry gives **managed allocations in KiB per operation / process peak RSS in MiB**. Pooled blocks can serve many operations. Allocation counts exclude retained capacity from previous operations.

| Input | Runtime | Previous | Current | PLMpegSharp | Pre-sized |
|---|---|---:|---:|---:|---:|
| 320x240.mpg | JIT | 19.3 / 45.8 | 18.1 / 45.6 | 1920.8 / 79.1 | 574.4 / 86.9 |
| 640x480.mpg | JIT | 374.6 / 52.4 | 19.7 / 46.3 | 3969.1 / 84.9 | 1354.5 / 89.1 |
| motion-b.mpg | JIT | 18.1 / 46.5 | 17.5 / 46.5 | 896.4 / 80.8 | 288.3 / 86.2 |
| motion.mpg | JIT | 17.8 / 46.9 | 17.3 / 47.1 | 384.4 / 73.3 | 248.3 / 86.1 |
| 320x240.mpg | AOT | 19.4 / 14.9 | 18.3 / 14.7 | 1920.8 / 52.7 | 574.4 / 59.2 |
| 640x480.mpg | AOT | 375.7 / 21.4 | 19.9 / 15.5 | 3969.2 / 57.5 | 1354.5 / 61.4 |
| motion-b.mpg | AOT | 18.3 / 15.7 | 17.7 / 15.7 | 896.4 / 51.8 | 288.3 / 58.4 |
| motion.mpg | AOT | 18.0 / 16.1 | 17.5 / 16.0 | 384.4 / 78.7 | 248.4 / 58.4 |

The source now rents 64 KiB blocks by default, avoids clearing bytes before writing them and checks whether a write fits before calculating a new block count. Compared with the previous 32 KiB default, median wall time improved by about 6% across the cases. The largest input used 19.7 KiB of new allocations per pass on JIT, down from 374.6 KiB. The retained download itself still occupies the full rented capacity. A 64 KiB block can leave up to 32 KiB more unused space than a 32 KiB block with the shared pool.

The `previous-64` control changes only the earlier client's block size. At equal block size the current implementation took less time in all 24 comparisons. Doubling to 128 KiB on the current build (`blocks-128`) made little difference to median time and doubled the allocation unit. A caller with a small budget can choose a smaller block.

## What was compared

Each operation includes retaining a growing MPEG-PS download, opening the demuxer, inspecting a prefix and two complete passes, two rewinds and disposal. The file bytes are already in memory. These are packet timings. Decoder and network time are outside the measurement.

- Mediana uses `AppendableByteSource`, the progressive MPEG-PS reader, `ContainerSession.VisitPacketsAsync` and `RewindAsync`. Rewinding repeats track discovery. The source rents blocks, retains all appended bytes and waits asynchronously when a read reaches the end of the buffered prefix.
- PLMpegSharp uses [DataBuffer.CreateForAppending](https://github.com/Justin113D/PLMpegSharp/blob/036a8acbd1ee684d11a1bafce15fbb26e1acbd94/PLMpegSharp/DataBuffer.cs#L163) and [Demux](https://github.com/Justin113D/PLMpegSharp/blob/036a8acbd1ee684d11a1bafce15fbb26e1acbd94/PLMpegSharp/Demux.cs). Its default initial array is 128 KiB and grows by resizing. The `peer-sized` control supplies the complete file size up front. Both use the same code to inspect borrowed payloads. [Player(DataBuffer)](https://github.com/Justin113D/PLMpegSharp/blob/036a8acbd1ee684d11a1bafce15fbb26e1acbd94/PLMpegSharp/Player.cs#L224) is private in this revision. The playback checks below use Mediana and FFmpeg only.

## Signal and timing checks

The four streams contain 1,232 distinct PES packets. Compare stream index, packet length, order and optional 90 kHz PTS with PLMpegSharp on every pass, including the prefix before the first rewind. The two complete passes matched each other. Concatenating the elementary payloads across the append boundary matched FFmpeg stream copy byte for byte on both tracks.

For playback, start with half the input minus three bytes and advance the application clock by 250 ms. Rewind before adding data. Advance again by 250 ms and start the next advance with insufficient data. Verify that the consumer is waiting, append the remaining bytes and signal completion. Drain, rewind and play to the end again. Compare the initial preview with the prefix of both complete plays.

Across the four distinct streams, each complete pass produced 420 pictures and 739,584 MP2 samples per channel. Planar YUV420 and stereo float32 PCM matched byte for byte across passes, builds, write sizes and runtimes. Check video timestamps against the start PTS and rational frame rate and audio against the start PTS plus the sample count divided by the sample rate. FFprobe's rounded audio clock allows one container tick. Compared with FFmpeg, peak absolute error was two video sample levels and below 0.0000013 for PCM. Video PSNR was 69.31–73.76 dB and audio SNR was 115.23–125.15 dB.

## Reproduction

1. Generate [the four MPEG-1 and MP2 inputs](../2026-12-15-playback-controls/README.md#inputs-and-reproduction) with FFmpeg 6.1.1 and verify [their digests](../2026-12-15-playback-controls/inputs.csv). Include synthetic video and camera motion with and without B pictures.
2. Build Release on Linux x64 with .NET SDK 11.0.100 and runtime 11.0.0. Compile PLMpegSharp revision `036a8acbd1ee684d11a1bafce15fbb26e1acbd94` and both clients in a single executable per revision. Repeat with Native AOT for linux-x64. Use one process at a time on logical CPU 3 of an Intel Core i5-12450H with `DOTNET_PROCESSOR_COUNT=1` and `DOTNET_TieredCompilation=0`.
3. Read the file once before timing. For each operation create a new buffer and append floor(file size / 2) minus three bytes in writes of at most 137, 4,096 or 32,768 bytes. Open the reader. Inspect floor(file size / 8,192) packets, rewind, then inspect the same number again. Append the rest with the same write size, signal the end and continue to EOF. Rewind and drain again. Count packets by stream and sum payload length, first byte and last byte. Reject mismatched counts or sums.
4. Warm up once, then time the greater of 12 operations or floor(48 MiB / file size). Divide stopwatch, process CPU and `GC.GetTotalAllocatedBytes(true)` deltas by that count. Peak RSS covers the entire process, including the preloaded input, runtime, GC, warmup and pool retention. `first_ms` and `replay_prefix_ms` are cumulative from batch start to the first packet and to the end of the second prefix in the first timed operation. Shuffle input groups and rotate client order across five rounds. Report medians per column.
5. Outside timing, compare the [elementary streams](../2026-12-15-pes-reads/README.md#reproduction) and [decoded output](../2026-12-15-ps-streaming/README.md#complete-decode-against-ffmpeg). In the validation CSV each row covers one file, revision, runtime and write size. The hashes cover complete compressed video, compressed audio, decoded YUV and decoded PCM in that order.
