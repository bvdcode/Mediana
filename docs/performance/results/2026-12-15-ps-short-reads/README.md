# Short sequential reads in MPEG program streams

[Using packet views](../../../video-guide.md#inspecting-sequential-packets) · [Six input hashes](../2026-12-15-pes-reads/inputs.csv) · [820 timings](runs.csv) · [Medians](measurements.csv) · [168 correctness checks](validation.csv)

With a 4 KiB read cap, visiting all packets took **12.2% less wall time in JIT and 10.7% less in Native AOT** than the previous Mediana build. The six-file totals were 5.5% and 3.6% lower than PLMpegSharp. These measurements cover opening the container, visiting packets through EOF and disposal. Video and audio decoding were checked separately.

Each total sums the six per-file medians. Negative changes indicate less elapsed time. The individual file table uses microseconds per file. The peer is [PLMpegSharp 036a8acb](https://github.com/Justin113D/PLMpegSharp/blob/036a8acbd1ee684d11a1bafce15fbb26e1acbd94/PLMpegSharp/Demux.cs). Mediana builds are `abc83272` and `b01a0ad5`.

## Six-file totals

| Build | Read cap (B) | Before (µs) | After (µs) | PLMpegSharp (µs) | After vs before | After vs peer | Faster than peer |
|---|---:|---:|---:|---:|---:|---:|---:|
| JIT | 3200 | 1876.9 | 1760.8 | 1784.2 | -6.2% | -1.3% | 5/6 |
| JIT | 4096 | 1550.6 | 1361.5 | 1440.2 | -12.2% | -5.5% | 6/6 |
| JIT | 32768 | 626.6 | 582.3 | 714.7 | -7.1% | -18.5% | 6/6 |
| AOT | 3200 | 1821.1 | 1687.9 | 1693.5 | -7.3% | -0.3% | 4/6 |
| AOT | 4096 | 1487.3 | 1327.6 | 1377.4 | -10.7% | -3.6% | 4/6 |
| AOT | 32768 | 611.7 | 559.5 | 680.9 | -8.5% | -17.8% | 6/6 |

## Individual files at 4 KiB

| Input | JIT before | JIT after | JIT peer | AOT before | AOT after | AOT peer |
|---|---:|---:|---:|---:|---:|---:|
| 320x240.mpg | 165.1 | 145.4 | 164.4 | 157.5 | 140.6 | 154.3 |
| 640x480.mpg | 368.9 | 326.0 | 334.9 | 354.8 | 319.1 | 315.9 |
| motion-b.mpg | 87.3 | 79.2 | 89.3 | 83.3 | 76.1 | 87.6 |
| motion.mpg | 78.2 | 68.2 | 82.4 | 73.2 | 70.5 | 86.6 |
| pack-4096.mpg | 364.9 | 323.0 | 324.5 | 348.1 | 313.1 | 312.4 |
| pack-512.mpg | 486.2 | 419.7 | 444.6 | 470.3 | 408.2 | 420.6 |

## CPU and memory at 4 KiB

| Build | CPU total (µs) | Allocated per file (KiB) | Peak RSS range (MiB) |
|---|---:|---:|---:|
| JIT before | 1546.4 | 6.27–6.40 | 49.6–51.7 |
| JIT after | 1358.8 | 6.23–6.37 | 49.7–51.9 |
| JIT peer | 1434.9 | 128.79–128.80 | 47.1–52.6 |
| AOT before | 1479.8 | 6.33–6.46 | 13.1–15.1 |
| AOT after | 1321.5 | 6.30–6.43 | 13.1–15.2 |
| AOT peer | 1366.1 | 128.77–128.81 | 13.3–19.1 |

## Waiting for input

| Input | Build | Calls | First packet (ms) | Full read (ms) | Allocated (KiB) |
|---|---:|---:|---:|---:|---:|
| motion.mpg | JIT | 64 → 63 | 2.50 → 1.36 | 71.98 → 70.95 | 49.6 → 32.9 |
| motion.mpg | AOT | 64 → 63 | 2.22 → 1.17 | 70.56 → 71.03 | 50.0 → 32.5 |
| 640x480.mpg | JIT | 341 → 340 | 2.43 → 1.38 | 375.24 → 371.68 | 226.1 → 145.9 |
| 640x480.mpg | AOT | 341 → 340 | 2.30 → 1.14 | 374.66 → 370.47 | 234.8 → 142.8 |

For delayed sources, each call including EOF awaited a one-millisecond timer. The arrows compare the two Mediana builds. One fewer call saved about a millisecond before the first packet. Total time on the delayed source was dominated by scheduling and the remaining reads. The peak RSS ranges above cover whole processes including warmup. The allocation column counts managed bytes per timed pass and excludes memory retained in pools.

## What changed

The previous reader requested a five-byte signature, then started each file read five bytes later than a reader starting at zero. In a separate 640×480 control, a 4 KiB file drain took 257.3 µs starting at zero and 271.7 µs when the first read was limited to five bytes. With the same two read patterns, PLMpegSharp took 317.3 and 336.6 µs. The control changes both offsets and call count.

For forward-only sources, progressive MPEG-PS and Matroska can now share the first available block with signature detection. The first read can use up to 32 KiB. The reader does not wait for the entire capacity once it has enough signature bytes. The next reads start after the bytes already supplied. The packet visitor parses complete units from the same span and advances the input cursor once per batch. A retained packet still pins its backing storage. Short refills and split start codes keep the original packet boundaries.

At 4 KiB, with preloaded input, the JIT total changed from 486.9 to 424.0 µs against 499.1 µs for PLMpegSharp. AOT changed from 441.9 to 388.8 µs against 461.1 µs. The separate JIT loop with independently owned packets took 2,096.0 µs on file input, down from 2,208.8 µs. That loop includes per-packet ownership costs.

PLMpegSharp remained faster on two 4 KiB AOT inputs by up to 1% and on three combinations at 3,200 bytes by up to 3.7%. Small differences can change sign on another run. Two of the six files are remuxes of the 640×480 program with different pack sizes.

## Correctness and reproduction

1. Generate the [same MPEG-1 video and MP2 streams](../2026-12-15-pes-reads/README.md#reproduction) and verify the hashes. Use the same unbuffered file adapter and process settings. Cap each read at 3,200, 4,096 or 32,768 bytes. For the 4 KiB memory control, copy from a preloaded array.
2. For Mediana register `MpegPsReaderFactory(MpegSystemsReadMode.Progressive)`, open an unknown-length sequential source and call `VisitPacketsAsync` with a callback returning true. The ownership control uses `ReadPacketAsync` and disposes each packet. For PLMpegSharp use `DataBuffer.CreateWithFile` and call `Demux.Decode()` until `HasEnded` is true. A null result while more data is available can mean that the payload spans multiple short reads. For example, with 3,200-byte reads on the 4,096-byte remux, stopping on the first null returns only 3 of 338 packets.
3. Use Linux x64, Intel Core i5-12450H, .NET SDK 11.0.100 Release, logical CPU 3, `DOTNET_PROCESSOR_COUNT=1` and `DOTNET_TieredCompilation=0`. Run both clients with JIT and with Native AOT. After one untimed pass, time the larger of 60 passes or floor(96 MiB / file size). For delayed reads time one pass. Run five rounds with shuffled input groups and rotating client order. Record stopwatch, process CPU, managed allocation and peak working set. The open and first-packet columns refer to the first timed pass. Check the complete file byte count and sum of payload lengths and first and last bytes on every run.
4. Outside timing, verify the 4,308 PES packets at each read cap. Stream indices, payload lengths and presentation times matched PLMpegSharp. Decode times matched the previous Mediana version. SHA-256 of the concatenated payloads per stream matched FFmpeg 6.1.1 stream copy.
5. Decode with 4 KiB reads and compare the presentation timeline with FFprobe, including the starting offsets. Both Mediana builds and both runtimes returned identical YUV and PCM bytes for 620 frames and 1,124,352 samples per channel. Against FFmpeg YUV420P and `mp2float`, the maximum absolute errors were 2 code values and 1.26 × 10⁻⁶ or less. Minimum video PSNR was 69.31 dB and minimum PCM SNR was 115.23 dB.
