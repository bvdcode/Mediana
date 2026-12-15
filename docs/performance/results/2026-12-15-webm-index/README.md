# Reading Matroska and WebM packets

[Input API](../../../matroska-ebml.md#sequential-input) · [Wall time, CPU, allocations and RSS](measurements.csv) · [Payload and decoded hashes](validation.csv) · [Reports](../../reports.md)

## Full compressed packet pass

Each operation includes opening the input, reading and releasing all packets and disposing the reader.
Indexed reads also build the tables used by seeking, presentation order and packet range queries.
The sequential columns compare the same forward traversal. All times are microseconds per file.
The percentage in the last column is the change in elapsed time relative to ManagedCodecs.Containers 0.19.0.

| File | Packets | Indexed before | Indexed after | Sequential | ManagedCodecs | Change |
|---|---:|---:|---:|---:|---:|---:|
| vp8-opus.webm | 588 | 403.3 | 334.2 | 138.4 | 170.9 | -19.0% |
| vp9-vorbis.webm | 566 | 410.6 | 348.2 | 144.8 | 158.7 | -8.8% |
| av1-opus.webm | 588 | 401.6 | 331.3 | 137.3 | 165.1 | -16.8% |
| long.webm | 9001 | 5892.9 | 5017.9 | 2004.4 | 3206.9 | -37.5% |
| live.webm | 588 | 390.8 | 331.8 | 137.5 | 177.8 | -22.7% |
| live.mkv | 588 | 392.1 | 351.0 | 140.8 | 177.0 | -20.5% |
| avc-aac.mkv | 2043 | 1543.0 | 1338.5 | 658.7 | 986.8 | -33.2% |

## CPU and memory of sequential reads

Each pair lists Mediana followed by ManagedCodecs. Allocations count managed bytes over a full pass.
Peak RSS is the process high water mark, including the runtime, fixture, output workspace and warm-up.

| File | CPU µs | Managed KiB | Peak RSS MiB |
|---|---:|---:|---:|
| vp8-opus.webm | 138.4 / 170.9 | 106.7 / 634.0 | 56.6 / 58.0 |
| vp9-vorbis.webm | 144.9 / 158.7 | 106.1 / 504.7 | 56.5 / 57.7 |
| av1-opus.webm | 137.4 / 165.1 | 106.6 / 552.3 | 56.8 / 57.7 |
| long.webm | 2005.7 / 3167.4 | 1502.9 / 7003.7 | 59.5 / 90.5 |
| live.webm | 137.6 / 177.9 | 106.5 / 634.0 | 56.5 / 57.9 |
| live.mkv | 140.9 / 177.0 | 106.5 / 634.0 | 56.6 / 57.8 |
| avc-aac.mkv | 659.0 / 979.0 | 358.7 / 3751.7 | 58.5 / 89.3 |

## Comparison boundaries

The original Mediana revision is `4c3d0216` and the measured revision is `06b082e8`.
The default for seekable files still prepares a full index. Sequential mode makes a
different trade-off. It can return the next owned packet as soon as its block is
available. It has no packet index, presentation sort or seek table. In particular
it cannot infer a corrected cadence from the entire video. The peer comparison
uses the public forward packet iterator and does not require random access.

A separate first-packet pass reports source bytes consumed by the time the first
packet is released. It uses a memory stream and the default window on a pooled
allocator without an explicit limit. It measures read-ahead, not a network latency
guarantee. The one-byte gated source in
[the reader tests](../../../../tests/Mediana.Tests/MatroskaSequentialReaderTests.cs)
stops supplying data at the first packet until the caller asks for more.

## Reproduction

Linux x64, Intel Core i5-12450H, .NET SDK 11.0.100, Release, runtime async,
`DOTNET_TieredCompilation=0`, `DOTNET_PROCESSOR_COUNT=2`, affinity to logical
CPUs 2 and 4. FFmpeg 6.1.1 generates fixtures. Use the
[three short recordings and the two-minute input](../2026-12-15-webm/README.md)
with the same parameters. The two live inputs use open-ended Segment sizes.

```sh
ffmpeg -i vp8-opus.webm -map 0 -c copy -live 1 live.webm
ffmpeg -i vp8-opus.webm -map 0 -c copy -live 1 live.mkv
ffmpeg -f lavfi -i testsrc2=size=640x360:rate=25 -f lavfi -i sine=frequency=500:sample_rate=44100 \
  -t 30 -g 50 -threads 2 -c:v libx264 -preset veryfast -b:v 800k -c:a aac avc-aac.mkv
```

Read the file into a byte array once. Reuse a read-only `MemoryStream` over that
array, rewind for each iteration and use a shared `ArrayPool<byte>` with
`MediaBufferAllocator.FromArrayPool(long.MaxValue, ArrayPool<byte>.Shared)`.
Take the following operations through EOF. Sum packet lengths, count packets,
dispose each owned packet before the next read and check that the allocator
returns to zero. No decoders or hashing run in the timed loop.

- For the indexed pass, reuse a `RandomAccessStreamByteSource`, call
  `MatroskaReader.OpenAsync` and loop over `ReadPacketAsync`. For index-only
  measurements dispose immediately after opening.
- For the sequential pass, construct a `StreamByteSource(input, leaveOpen: true)`
  and use `MatroskaSequentialReader.OpenAsync` and `ReadPacketAsync`.
- For ManagedCodecs.Containers 0.19.0 construct
  `new MatroskaDemuxer(input, true)` and enumerate `ReadPackets()`.

Use a new process per file and operation. Warm up eight times, collect garbage,
then take the median of seven batches of 90 passes for short inputs, 7 for
`long.webm` and 21 for `avc-aac.mkv`. Repeat three times with different operation
orders and take the per-metric median. Measure with `Stopwatch`,
`Process.TotalProcessorTime`, `GC.GetTotalAllocatedBytes(true)` and
`Process.PeakWorkingSet64`. Peak RSS includes the same preallocated output
workspace in each process. Individual sub-millisecond differences can be noisy.

## Independent checks

All 13,962 packets agreed in aggregate count, byte count and per-track SHA-256
of concatenated payloads between both indexed revisions, the managed and Linux
x64 Native AOT sequential readers, and ManagedCodecs. FFmpeg stream copy to
the data muxer yielded the same two payload hashes for each file. The AOT
consumer was built without the comparison package, with AOT compatibility
checks enabled and warnings treated as errors.

For the six VP8, VP9 and AV1 inputs, copy the forward source through
`MediaEngine.RemuxAsync` into a non-seekable WebM destination. Managed and
AOT output bytes agreed. Reopen each output sequentially and check the packet
hashes again. FFprobe agreed on each track's packet PTS, flags and sizes.
FFmpeg decoded identical YUV420P and PCM16LE byte streams before and after
copying. AVC and AAC were checked as Matroska input only.

## Short audio inputs

[Additional measurements and hashes](short-audio.csv) use the
[Matroska test inputs](../../../../tests/Mediana.Tests/Data/Matroska/README.md)
and 750 repetitions per batch. The comparison includes opening each recording.
Packet counts agreed across the managed indexed reader,
sequential JIT and Native AOT readers and ManagedCodecs. The concatenated payload hashes also agreed with FFmpeg.

| File | Packets | Mediana µs | ManagedCodecs µs |
|---|---:|---:|---:|
| aac-lace-ebml.mka | 3 | 7.1 | 3.8 |
| aac-lace-group-ebml.mka | 3 | 7.6 | 4.1 |
| aac-lace-xiph.mka | 3 | 7.1 | 3.8 |
| aac-lace-fixed.mka | 3 | 7.1 | 3.6 |
| opus-mono.webm | 52 | 19.1 | 15.1 |
| vorbis-mono.webm | 46 | 32.6 | 13.8 |

Mediana took longer on each of these short audio cases. It allocated 6.7–18.3 KB
per pass compared with 69.1–89.3 KB, while process RSS was 1.4–1.8 MiB higher.
Mediana parses Vorbis setup modes to calculate sample counts and supports
sample-accurate timing and trimming. The comparison checks packet payloads
and does not establish equivalent audio timing work.

The separate `movie-two-audio.mkv` check returned 143 packets and 47,367
bytes from both Mediana paths, with all three track hashes matching FFmpeg.
FFprobe counted 30 video packets, 58 packets on the first AAC track and
55 on the second. The tested ManagedCodecs iterator returned 88 packets and
36,281 bytes matching only the video and first AAC track. Since the work
differs, that input is excluded from the speed comparison.
