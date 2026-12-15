# Forward MPEG-PS playback

[Playback API](../../../playback.md#play-while-data-arrives) · [Input generation](../2026-12-15-playback-controls/README.md#inputs-and-reproduction) · [Input digests](../2026-12-15-playback-controls/inputs.csv) · [240 runs](runs.csv) · [Medians](measurements.csv) · [64 validation runs](validation.csv)

On four MPEG-1 Video and MP2 program streams, the first video callback used **8–36 KiB** of input with forward reads capped at 4 KiB. Indexed playback read 254–1,387 kB to open and then fetched the selected pictures and audio. Both paths delivered identical YUV, PCM and timestamps through the end of every file.

## First picture

The table shows bytes read by the first video callback, including lookahead. A repeated range counts every time. The prior indexed path uses Mediana `14debc4a`. Forward playback uses `4128181f`. The last three columns give median milliseconds to the callback as Mediana forward / [PLMpegSharp 036a8acb](https://github.com/Justin113D/PLMpegSharp/blob/036a8acbd1ee684d11a1bafce15fbb26e1acbd94/PLMpegSharp/Player.cs).

| Input | Indexed bytes | Forward bytes | PLMpegSharp bytes | Cold JIT ms | Warm JIT ms | Cold AOT ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 320x240.mpg | 603618 | 20485 | 20480 | 70.38 / 23.84 | 0.87 / 1.59 | 1.05 / 1.73 |
| 640x480.mpg | 1420471 | 36869 | 36864 | 75.64 / 47.68 | 1.76 / 4.59 | 2.32 / 4.75 |
| motion-b.mpg | 302042 | 8197 | 8192 | 76.00 / 26.62 | 0.87 / 1.80 | 1.09 / 1.85 |
| motion.mpg | 260036 | 8197 | 8192 | 71.40 / 26.14 | 0.84 / 1.68 | 1.04 / 1.81 |

A cold JIT process still spends more time reaching the first frame in Mediana. In Native AOT and after warm-up, Mediana delivers it sooner on each input. Five extra bytes in the forward column come from probing the source. The session replays that prefix from memory.

## Matched playback

PLMpegSharp returned two fewer frames on each complete pass in this test. The timing interval below ends at 3.79 seconds so the callbacks receive equal picture and sample counts. These measurements compare time for equal amounts of output. Signal accuracy differs. Values are Mediana forward / PLMpegSharp after warm-up, with samples per channel, CPU and elapsed time per play, managed bytes per play and peak process memory.

| Input | Build | Pictures | Samples | Wall ms | CPU ms | Allocated KiB | Peak RSS MiB |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 320x240.mpg | JIT | 95 | 182016 | 27.17 / 72.72 | 27.11 / 72.58 | 236.98 / 6956.89 | 47.39 / 50.27 |
| 640x480.mpg | JIT | 95 | 182016 | 70.01 / 205.91 | 69.87 / 205.48 | 1064.52 / 24598.52 | 50.50 / 56.41 |
| motion-b.mpg | JIT | 114 | 168192 | 29.05 / 93.41 | 28.98 / 93.22 | 221.77 / 15213.80 | 47.59 / 51.85 |
| motion.mpg | JIT | 95 | 168192 | 23.25 / 73.80 | 23.17 / 73.80 | 194.58 / 13038.36 | 47.43 / 51.93 |
| 320x240.mpg | AOT | 95 | 182016 | 29.63 / 68.85 | 29.57 / 68.67 | 237.01 / 12868.24 | 14.47 / 20.59 |
| 640x480.mpg | AOT | 95 | 182016 | 76.73 / 190.67 | 76.55 / 190.29 | 1064.56 / 45844.64 | 17.52 / 25.41 |
| motion-b.mpg | AOT | 114 | 168192 | 31.09 / 88.16 | 31.03 / 87.95 | 221.81 / 28053.10 | 14.62 / 21.89 |
| motion.mpg | AOT | 95 | 168192 | 24.67 / 68.92 | 24.63 / 68.74 | 194.61 / 23382.19 | 14.44 / 22.01 |

Warm JIT playback took 23.2–70.0 ms forward and 23.1–70.8 ms indexed. Forward playback reduced managed allocations on three files. The 640×480 run allocated 1,090,072 bytes per play compared with 545,912 bytes indexed. Peak process memory there was 50.5 MiB forward and 49.1 MiB indexed.

## Packet reading without decoding

The [subsequent packet view comparison](../2026-12-15-pes-reads/README.md) measures scoped access alongside the owned packets used here.

Read through EOF. The prior and current random-access runs use progressive opening. Forward input exposes no length or range reads. Each column gives median warm JIT microseconds / allocated KiB per file. All builds returned equal counts and equal concatenated elementary payloads per track. PLMpegSharp borrows the current packet until the next decode. Mediana supplies an independently disposable packet that can survive a refill or reader disposal.

| Input | Read cap | Previous random | Current random | Current forward | PLMpegSharp Demux |
| --- | ---: | ---: | ---: | ---: | ---: |
| 320x240.mpg | 4 KiB | 331.9 / 785.3 | 224.4 / 71.8 | 234.7 / 72.1 | 161.9 / 128.8 |
| 320x240.mpg | 32 KiB | 237.8 / 785.3 | 108.1 / 55.1 | 108.5 / 55.3 | 86.8 / 128.8 |
| 640x480.mpg | 4 KiB | 631.6 / 1743.5 | 534.1 / 161.7 | 561.8 / 162.0 | 349.9 / 128.8 |
| 640x480.mpg | 32 KiB | 410.8 / 1743.5 | 237.5 / 122.4 | 244.5 / 122.6 | 159.6 / 128.8 |
| motion-b.mpg | 4 KiB | 210.7 / 435.6 | 122.5 / 38.8 | 119.5 / 39.0 | 90.8 / 128.8 |
| motion-b.mpg | 32 KiB | 162.5 / 435.6 | 62.1 / 30.4 | 61.9 / 30.7 | 60.8 / 128.8 |
| motion.mpg | 4 KiB | 187.8 / 386.3 | 104.0 / 34.2 | 108.3 / 34.4 | 84.8 / 128.8 |
| motion.mpg | 32 KiB | 150.3 / 386.3 | 54.9 / 27.0 | 56.4 / 27.3 | 58.4 / 128.8 |

The previous reader opened after 65,541 bytes. The new reader opened after 4,101 bytes with the 4 KiB cap. With a 32 KiB cap the forward source replayed the five probe bytes before filling the opening window. Every forward packet pass read exactly the file size. The isolated demux still trails PLMpegSharp on seven of eight comparisons.

The intermediate `unpooled` run used `cefd7417`. On 640×480 and 4 KiB reads it allocated 11,143,792 bytes per pass. Reusing window storage, reading the source length once and parsing buffered units directly reduced that to 165,590 bytes on the same range source. The previous implementation allocated 1,785,394 bytes.

## Complete decode against FFmpeg

Values are Mediana / PLMpegSharp, covering all callbacks received on each full pass. PSNR uses the visible planar YUV bytes and a peak of 255. PCM SNR uses stereo float32 in channel order, without adjustment for alignment, gain or polarity. The peer image comparison covers its returned prefix.

| Input | Pictures | Samples per channel | Video PSNR dB | Audio SNR dB |
| --- | ---: | ---: | ---: | ---: |
| 320x240.mpg | 100 / 98 | 192384 / 192384 | 71.08 / 42.01 | 125.15 / -3.50 |
| 640x480.mpg | 100 / 98 | 192384 / 192384 | 73.76 / 43.55 | 125.15 / -3.50 |
| motion-b.mpg | 120 / 118 | 177408 / 177408 | 69.36 / 53.04 | 115.23 / -3.47 |
| motion.mpg | 100 / 98 | 177408 / 177408 | 69.31 / 65.45 | 115.23 / -3.47 |

All 420 Mediana video timestamps matched the first video PTS plus the frame number divided by the frame rate. Every audio block started on the sample clock anchored to its first PTS. FFprobe timestamps agreed to one 90 kHz tick where provided. Maximum absolute difference from FFmpeg was two code values for video and 0.00000126 for audio. The forward, indexed and Native AOT Mediana outputs matched byte for byte.

## Reproduction

- Use the four inputs linked above, FFmpeg 6.1.1, Linux x64, Intel Core i5-12450H, .NET SDK 11.0.100, runtime 11.0.0 and Release settings. Build the pinned PLMpegSharp sources alongside the driver for both IL and linux-x64 Native AOT. Pin one process at a time to logical CPU 3 with `DOTNET_PROCESSOR_COUNT=1`.
- Read a local cached file with an unbuffered `FileStream` and a cap of 4,096 or 32,768 bytes per read. Count returned bytes at the read boundary. Wrap the same reads in `IByteSource` with unknown length for forward playback or `IRandomAccessByteSource` for the range runs. PLMpegSharp uses its public `Player(FileStream, false)` and `Demux(DataBuffer.CreateWithFile(file, false))` entry points with access to the file length. These timings include local file opening, reads and disposal. They exclude launching the process, building the Mediana engine, network delays, display and audio devices.
- Use `OpenPlaybackAsync` and `Player.Decode` with zero audio lead. Run 189 advances of 20 ms and a final 10 ms. Read a luma byte and the first two PCM values in each callback. For full validation, advance for up to 216 steps of 20 ms, stopping earlier at end of playback. For packet measurements, call `OpenContainerAsync` then `ReadPacketAsync` through EOF, disposing each packet after sampling its first byte, last byte and length. Use `Demux.Decode` for the peer.
- Run three shuffled rounds, rotating the client order. Cold runs use one pass in a new process. Warm runs set `DOTNET_TieredCompilation=0`, play one untimed pass and time three new playback sessions or 40 new demux sessions. Take the median by metric across processes. Use Stopwatch, TotalProcessorTime, GetTotalAllocatedBytes and PeakWorkingSet64. First callback and open times refer to the first measured pass. RSS includes runtime and warm-up.
- Validate outside the timers with `ffmpeg -i input.mpg -map 0:v:0 -fps_mode passthrough -pix_fmt yuv420p -f rawvideo ref.yuv` and `ffmpeg -c:a mp2float -i input.mpg -map 0:a:0 -f f32le ref.f32`. Compare packet payload digests, all reported timestamps, output counts and decoded bytes. The [reader tests](../../../../tests/Mediana.Tests/MpegProgramStreamTests.cs) also cover fragmented system headers, driver cancellation and retained leases. The [playback tests](../../../../tests/Mediana.Tests/SequentialPlaybackTests.cs) cover producer pauses, frame order and the shared budget.
