# Sequential MPEG-PS packet reading

[API and ownership](../../../video-guide.md#inspecting-sequential-packets) · [Earlier playback comparison](../2026-12-15-ps-streaming/README.md) · [Inputs](inputs.csv) · [600 measurements](runs.csv) · [Medians](measurements.csv) · [54 correctness runs](validation.csv)

For a caller that inspects each packet and moves on, `VisitPacketsAsync` took **22–50% less time** and allocated **77–99% fewer managed bytes** than the earlier `ReadPacketAsync` loop on six files. The API choice accounts for most of the gain. The existing ownership API still allocates leases and changed by at most 4% in either direction.

## File throughput

Each row covers opening a cached local file, discovering streams, inspecting every PES payload, reading to EOF and disposing resources. Columns show median wall time in **microseconds per file** over five warm rounds. The two builds are `b0eb4a0d` and `e5339b95`. PLMpegSharp uses [Demux.Decode](https://github.com/Justin113D/PLMpegSharp/blob/036a8acbd1ee684d11a1bafce15fbb26e1acbd94/PLMpegSharp/Demux.cs), whose packets refer to a reusable buffer. Compare it with the view columns. No packet was retained during timing.

| Input | Read cap | Previous owned | Current owned | View | PLMpegSharp | View AOT | PLMpegSharp AOT |
|---|---:|---:|---:|---:|---:|---:|---:|
| 320x240.mpg | 4 KiB | 210.4 | 207.6 | 156.8 | 153.0 | 155.0 | 146.4 |
| 320x240.mpg | 32 KiB | 95.5 | 93.6 | 62.3 | 79.1 | 60.2 | 74.9 |
| 640x480.mpg | 4 KiB | 492.5 | 477.8 | 367.5 | 339.4 | 353.7 | 325.7 |
| 640x480.mpg | 32 KiB | 216.7 | 215.4 | 139.8 | 153.2 | 134.4 | 144.8 |
| motion.mpg | 4 KiB | 96.0 | 92.9 | 73.5 | 79.1 | 72.0 | 76.8 |
| motion.mpg | 32 KiB | 45.6 | 44.9 | 33.1 | 49.8 | 31.3 | 46.8 |
| motion-b.mpg | 4 KiB | 110.1 | 107.6 | 84.4 | 88.5 | 83.2 | 86.1 |
| motion-b.mpg | 32 KiB | 51.3 | 51.1 | 35.9 | 51.2 | 33.9 | 48.3 |
| pack-512.mpg | 4 KiB | 748.7 | 747.2 | 473.4 | 427.8 | 462.5 | 410.4 |
| pack-512.mpg | 32 KiB | 458.0 | 471.0 | 229.5 | 233.0 | 221.9 | 221.7 |
| pack-4096.mpg | 4 KiB | 446.7 | 443.5 | 346.8 | 325.4 | 334.0 | 310.2 |
| pack-4096.mpg | 32 KiB | 174.6 | 172.9 | 122.1 | 136.9 | 112.8 | 129.9 |

At 32 KiB the JIT view finished first against PLMpegSharp on all six files, by factors of 1.01–1.51×. With Native AOT, five were faster and the 512-byte pack case differed by less than 0.1%. At 4 KiB both builds trailed on four files. The largest gap was 10.7% for JIT and 12.7% for AOT. Differences of a few percent can vary between runs.

## CPU and memory

Each pair gives Mediana view / PLMpegSharp for warm JIT. CPU is process CPU time per file, allocations are managed KiB per file and RSS is the peak of the entire process in MiB. The latter includes runtime startup, the warmup and all timed passes.

| Input | Read cap | CPU µs | Allocated KiB | Peak RSS MiB |
|---|---:|---:|---:|---:|
| 320x240.mpg | 4 KiB | 156.5 / 152.4 | 6.2 / 128.8 | 51.5 / 52.3 |
| 320x240.mpg | 32 KiB | 62.1 / 78.7 | 6.2 / 128.8 | 51.5 / 60.5 |
| 640x480.mpg | 4 KiB | 366.6 / 338.6 | 6.2 / 128.8 | 50.2 / 50.6 |
| 640x480.mpg | 32 KiB | 139.4 / 152.4 | 6.2 / 128.8 | 50.4 / 52.8 |
| motion.mpg | 4 KiB | 73.3 / 78.7 | 6.2 / 128.8 | 54.2 / 63.9 |
| motion.mpg | 32 KiB | 33.0 / 49.5 | 6.2 / 128.8 | 54.3 / 80.3 |
| motion-b.mpg | 4 KiB | 84.2 / 87.4 | 6.2 / 128.8 | 53.6 / 55.9 |
| motion-b.mpg | 32 KiB | 35.8 / 50.9 | 6.2 / 128.8 | 53.5 / 72.8 |
| pack-512.mpg | 4 KiB | 472.3 / 426.6 | 6.2 / 128.8 | 50.2 / 50.6 |
| pack-512.mpg | 32 KiB | 228.8 / 231.8 | 6.2 / 128.8 | 50.1 / 53.0 |
| pack-4096.mpg | 4 KiB | 346.0 / 324.2 | 6.4 / 128.8 | 50.2 / 50.5 |
| pack-4096.mpg | 32 KiB | 121.8 / 136.6 | 6.2 / 128.8 | 50.3 / 52.9 |

On 640×480 at 4 KiB, moving from the earlier owned loop to the view reduced managed allocations from 165,856 to 6,392 bytes. The view reuses an exclusive input window until a callback retains a packet. Retention publishes the underlying storage and prevents reuse of that allocation while the packet is live. The opening queue still owns packets. For Native AOT the view used 13.5–17.6 MiB peak RSS across the six files and both read caps, compared with 16.4–44.1 MiB for PLMpegSharp.

## Isolating short reads

Median JIT wall time in microseconds for the 1,386,496-byte file with 677 packets. The memory feed uses the same read interface, offsets and size caps, with a preloaded array instead of a file read for each transfer.

| Source | Cap | Read only | Earlier reader directly | Earlier session | View | PLMpegSharp |
|---|---:|---:|---:|---:|---:|---:|
| file | 4 KiB | 265.8 | 461.4 | 492.5 | 367.5 | 339.4 |
| file | 32 KiB | 86.4 | 204.1 | 216.7 | 139.8 | 153.2 |
| memory | 4 KiB | 40.6 | 185.2 | 192.4 | 99.6 | 98.7 |
| memory | 32 KiB | 37.6 | 147.3 | 156.5 | 82.6 | 101.0 |

At 4 KiB, the 28 µs file gap shrank to under 1 µs with preloaded data. The session reads a five-byte probe, replays it once and makes 341 source calls including EOF. PLMpegSharp makes 340. Both read exactly the file size. These controls isolate the effect of input delivery without attributing the entire difference to a single call.

## Correctness

For each input, compare all packet stream indices, payload lengths and presentation times at 90 kHz with PLMpegSharp. Compare decode times with the previous reader. The concatenated payloads for each stream matched FFmpeg stream copy byte for byte across all 4,308 packets. The six passes include two different packings of the same elementary streams.

Full MPEG-1 video and MP2 playback returned 620 pictures and 1,124,352 audio samples per channel. Decoded YUV420 and stereo float32 PCM were identical across the previous reader, current reader and Native AOT. Timestamps matched the frame and sample clocks from FFprobe. Compared with FFmpeg, the maximum absolute error was two 8-bit sample levels for video and below 0.0000013 for audio. The [validation table](validation.csv) gives per-input SHA-256, PSNR and SNR. Rows ending in `-pes` count packets and hash concatenated compressed payloads. Rows named `ps` count decoded frames and samples per channel.

## Reproduction

1. Generate the [four MPEG-1 and MP2 inputs](../2026-12-15-playback-controls/README.md#inputs-and-reproduction). Remux the 640×480 input with FFmpeg 6.1.1 using `ffmpeg -i 640x480.mpg -map 0 -c copy -packetsize 512 -f mpeg pack-512.mpg` and repeat for 4096. Check the input digests.
2. Use Linux x64, Intel Core i5-12450H, SDK 11.0.100 and runtime 11.0.0 Release. Compile the pinned PLMpegSharp source and both clients in one executable per build. Use one process at a time on logical CPU 3 with `DOTNET_PROCESSOR_COUNT=1` and `DOTNET_TieredCompilation=0`. Repeat the two borrowing clients with a Linux x64 Native AOT publish.
3. Use an unbuffered `FileStream` with both read overloads sharing one capped `RandomAccess.Read` and position update. For memory runs substitute a copy from the preloaded bytes. Reopen on every pass. Feed the same source to `DataBuffer.CreateWithFile` or to an unknown-length sequential `IByteSource`. Register only `MpegPsReaderFactory(MpegSystemsReadMode.Progressive)` for container detection.
4. Use `OpenContainerAsync` and either dispose each `ReadPacketAsync` result (`ps-pes`) or visit each view (`view-pes`). For `peer-pes`, loop over `Demux.Decode()`. Count video and audio packets separately and sum each payload length plus its first and last byte for the guard. The `bare-pes` control opens the factory directly. The `raw-pes` control drains into a pooled 32 KiB buffer and counts reads with data instead of PES packets.
5. After one untimed pass, time the larger of 120 passes or floor(192 MiB / input size). Rotate client order and shuffle input groups in each of five rounds. Divide stopwatch, process CPU and `GC.GetTotalAllocatedBytes(true)` deltas by passes. The open and first-packet columns in the CSV cover the first pass of each timed batch, including any remaining first-call costs. They are separate from throughput.
6. Outside timing, use 4 KiB reads, export packets in track order and compare with `ffmpeg -i input.mpg -map 0:v:0 -c copy -f mpeg1video video.m1v` and `ffmpeg -i input.mpg -map 0:a:0 -c copy -f mp2 audio.mp2`. Use the [full playback checks](../2026-12-15-ps-streaming/README.md#complete-decode-against-ffmpeg) for the decoded signals.
