# WebM recording and packet reading

[Container API](../../../matroska-ebml.md#webm-and-matroska-recording) ·
[Measurements](measurements.csv) · [SHA-256 checks](validation.csv) ·
[Reports](../../reports.md)

## Reading the entire input

These measurements include opening, reading and releasing every compressed
packet and disposing the reader. `Mediana.Containers.Matroska` builds an
index for random access and recovers audio and presentation clocks.
The comparison measures the shared sequential task. No seeking or decoding
is timed. In a separate pass every video and audio payload hash and packet
count agreed with ManagedCodecs.Containers 0.19.0.

| Input | Packets | Previous ms | Current ms | ManagedCodecs ms | Allocated KB current / peer | Peak RSS MiB current / peer |
|---|---:|---:|---:|---:|---:|---:|
| VP8 + Opus | 588 | 0.530 | 0.393 | 0.176 | 181 / 649 | 57.5 / 58.0 |
| VP9 + Vorbis | 566 | 0.546 | 0.409 | 0.159 | 179 / 517 | 57.4 / 57.8 |
| AV1 + Opus | 588 | 0.535 | 0.400 | 0.165 | 181 / 566 | 57.3 / 57.6 |
| VP8 + Opus, 120 s | 9,001 | 8.194 | 5.828 | 3.166 | 2,540 / 7,171 | 61.6 / 90.6 |

Full reads took 25–29% less time than at `8ec209a1`. Mediana took
1.84–2.57× as long as ManagedCodecs. The current Mediana commit is `a87ee58b`.
The previous and current Mediana CPU times for the long file were 8.203
and 5.829 ms. ManagedCodecs used 3.172 ms.

Opening the long input alone took 4.468 ms before and 3.223 ms after.
Profiling identified presentation sorting, clock arithmetic and searches
for the current packet during sequential reads. The reader skips both sorts
on ordered timelines, advances per-track positions after successful reads,
and advances native audio clocks by integer sample counts. Index pages grow
up to 64 KiB when both budgets are unrestricted. Explicit index or buffer
budgets retain the previous 4 KiB page policy. Warm allocations at open fell
from 896,929 to 19,792 bytes. Live index storage remains charged to the
allocator. Full reads of short inputs allocate about 5% more than before,
including storage for original block timestamps retained through packet copies.

## Recording

The copy operation is `MediaEngine.RemuxAsync` into a reused memory stream,
with or without seeking, including input indexing, all packets and writer
completion. There is no codec work in this measurement. No comparable
WebM writer was found in ManagedCodecs.Containers 0.19.0.

| Input | Indexed file ms | Forward only ms | Indexed / forward bytes |
|---|---:|---:|---:|
| VP8 + Opus | 0.657 | 0.648 | 385,835 / 385,460 |
| VP9 + Vorbis | 0.692 | 0.683 | 252,243 / 251,869 |
| AV1 + Opus | 0.670 | 0.644 | 301,432 / 301,057 |
| VP8 + Opus, 120 s | 9.596 | 9.744 | 4,035,916 / 4,033,798 |

## Independent playback

- FFmpeg 6.1.1 decoded the originals, indexed copies and forward-only copies
  to identical YUV420P pictures and signed 16-bit PCM. Each short file had
  220 pictures. Each Opus file yielded 352,800 samples per channel and the
  Vorbis file yielded 352,832. The long recording yielded 3,000 pictures
  and 5,760,000 samples per channel. FFprobe packet PTS and sync flags agreed
  per track. Seeking to 0.1, 3.67 and 6.2 seconds on the short indexed files
  and 1.6, 58.72 and 99.2 seconds on the long file returned the same pictures
  as sequential decoding of the originals.
- For a separate recording, `Vp8EncoderFactory(32, 10)` produced 39 pictures
  at 128×96 and 30 fps. The writer interleaved them with the Opus packets in
  the [stereo Ogg sample](../../../../tests/Mediana.Containers.Ogg.Tests/Data/opus-stereo.ogg).
  FFmpeg and Mediana returned identical native video. FFmpeg recovered exactly
  the original stereo PCM, 65,760 samples per channel.
- Two 30-picture VP8 and VP9 alpha inputs with Opus retained all four YUVA420P
  planes under libvpx and libvpx-vp9. All 120 picture hashes and timestamps from
  [the FATE VP8 alpha recording](https://fate-suite.ffmpeg.org/vp8_alpha/vp8_video_with_alpha.webm)
  also matched after copying. Both recording modes were checked.
- Copying the [Ogg recordings](../../../../tests/Mediana.Containers.Ogg.Tests/Data)
  to audio-only WebM preserved both stereo channels exactly under FFmpeg.
  The Opus sample has 65,760 samples per channel. The Vorbis sample has 60,417.
- A Linux x64 Native AOT consumer produced the same 17 outputs byte for byte
  as the JIT consumer. Both used managed Mediana codecs and containers.
  FFmpeg, FFprobe and libvpx ran separately for verification.

## Reproduction

Ubuntu 24.04 x64, Intel Core i5-12450H, .NET SDK 11.0.100, runtime 11.0.0,
Release, runtime async enabled, tiered compilation disabled, CPU affinity
2 and 4, processor count 2. Each row is the median of three fresh processes,
with the operation order reversed in the second round. Each process warms up
eight calls, collects garbage, then takes the median of seven batches of 65
complete calls for short files or six for the long file. Time uses Stopwatch
and process CPU time. Allocations use GC.GetTotalAllocatedBytes across the
process. Peak RSS includes startup and warmup. Each Mediana call returned
the shared array pool budget to zero. The input is an immutable in-memory
file. File I/O, startup and hashing are outside the timed calls.

Read using `MatroskaReader.OpenAsync` with `RandomAccessStreamByteSource`
and `MediaBufferAllocator.FromArrayPool(long.MaxValue, ArrayPool<byte>.Shared)`.
Consume `ReadPacketAsync` through EOF and dispose each packet before the next
read. For the comparison, construct `ManagedCodecs.Containers.MatroskaDemuxer`
with the same seekable input and enumerate `ReadPackets()`. Count packets
and sum payload lengths in both loops. For the open-only rows, dispose the
reader immediately after opening.

Generate the four inputs with FFmpeg 6.1.1.

```bash
make_short_webm() {
    local file="$1"
    shift
    ffmpeg -f lavfi -i testsrc2=size=320x180:rate=30000/1001 \
        -f lavfi -i sine=frequency=887:sample_rate=48000 -t 7.35 \
        -g 30 -threads 2 -b:v 320k "$@" "$file"
}
make_short_webm vp8-opus.webm -c:v libvpx -deadline realtime -cpu-used 6 -c:a libopus
make_short_webm vp9-vorbis.webm -c:v libvpx-vp9 -deadline good -cpu-used 4 \
    -lag-in-frames 16 -auto-alt-ref 1 -c:a libvorbis
make_short_webm av1-opus.webm -c:v libaom-av1 -cpu-used 8 -c:a libopus
ffmpeg -f lavfi -i testsrc2=size=160x96:rate=25 \
    -f lavfi -i sine=frequency=663:sample_rate=48000 -t 120 \
    -c:v libvpx -deadline realtime -cpu-used 6 -g 50 -threads 2 \
    -b:v 180k -c:a libopus long.webm
```

Container IDs and encoder decisions can vary between runs. Compare payload
hashes, timestamps and decoded output against the actual input for each run.
