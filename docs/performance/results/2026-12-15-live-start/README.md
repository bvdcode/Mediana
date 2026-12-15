# Live startup and audio packet scheduling

[Streaming reports](../../reports.md#streaming) · [Playback API](../../../live-media.md#live-playback)

Mediana `04770396` and ManagedCodecs.Playback 0.19.0, .NET SDK 11.0.100
on Ubuntu 24.04 x64, Intel Core i5-12450H. The video test changes how the
application is published. The audio test changes the Mediana library.
All times are in milliseconds. Parentheses show observed minima and maxima
around a median. CPU covers the client process, including background work.
Managed allocations use the delta of `GC.GetTotalAllocatedBytes(true)`.
Peak RSS covers the process lifetime.

## Video startup

[ReadyToRun](https://learn.microsoft.com/en-us/dotnet/core/deploying/ready-to-run)
reduced Mediana's median time to the first RGBA frame by 60% over HTTP
and 44% over HTTPS in the matched-picture test. Publishing the **same
client containing both libraries** grew its output directory from 3.91
to 8.79 MiB. Both variants require the installed .NET runtime.

Publish the same Release project twice. Keep tiered compilation enabled
for both applications. Use the same runtime identifier on the client host.

```sh
dotnet publish -c Release -r linux-x64 --self-contained false -p:PublishReadyToRun=false -o out/il
dotnet publish -c Release -r linux-x64 --self-contained false -p:PublishReadyToRun=true -o out/ready
```

Use the [GStreamer H.264 display setup, input commands and RGBA verification](../2026-12-15-rtsp-tunnel/README.md#video-display).
Pin a fresh client process to CPU 3 and a separate GStreamer RTSP Server
1.24.2 to CPU 4. Use 320×180 over HTTP and 640×360 over HTTPS with a pinned
certificate. Poll `TakeLatest` with a 1 ms delay in both libraries.
Rotate the order of all four combinations on each repetition. Clock from
before opening the engine or player until the first RGBA buffer is ready,
excluding process launch and allocation of the client-side output buffer.
The CPU and allocation counters include hashing the result, and stop before
session disposal. Use process-wide `System.Runtime.JitInfo` deltas to track
compilation across threads. Compilation can overlap network waits.

### Matching picture zero

After the first picture, insert a 500 ms gap before the next packet
without changing the elementary bytes. The source time base is 1/1000.
Use the following command for both Matroska inputs.

```sh
ffmpeg -i input.mkv -map 0:v -c copy \
  -bsf:v 'setts=pts=PTS+if(eq(N\,0)\,0\,500):dts=DTS+if(eq(N\,0)\,0\,500)' delayed.mkv
```

Verify the first timestamps are 0, 540, 580 and 620 ms. Each of the
[64 observations](cold.csv) returned picture zero without a replacement.
For each library, the RGBA hash for the clip was identical on both builds.
Against the double-precision BT.601 conversion of FFmpeg's YUV output,
Mediana matched each RGB component. The maximum channel difference for
ManagedCodecs was two, with RGB PSNR of 52.36 and 53.44 dB respectively.

| Size | Publication | Client | First RGBA | JIT time | Methods | CPU | Allocated, MiB | Peak RSS, MiB |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 320×180 | IL | Mediana | 161.22 (148.31–173.44) | 124.13 | 1357 | 145.00 | 0.50 | 59.18 |
| 320×180 | IL | ManagedCodecs | 108.00 (103.92–112.02) | 90.10 | 984 | 94.24 | 0.80 | 52.70 |
| 320×180 | ReadyToRun | Mediana | 64.65 (61.03–69.32) | 20.63 | 222 | 50.42 | 0.50 | 56.21 |
| 320×180 | ReadyToRun | ManagedCodecs | 70.68 (68.44–78.86) | 35.62 | 375 | 59.46 | 0.80 | 53.53 |
| 640×360 | IL | Mediana | 248.30 (239.55–254.49) | 151.55 | 1632 | 230.69 | 1.72 | 68.53 |
| 640×360 | IL | ManagedCodecs | 185.62 (181.74–205.75) | 108.39 | 1173 | 171.44 | 3.11 | 63.00 |
| 640×360 | ReadyToRun | Mediana | 139.88 (134.77–159.23) | 39.34 | 345 | 124.40 | 1.67 | 68.94 |
| 640×360 | ReadyToRun | ManagedCodecs | 153.52 (145.20–160.67) | 51.76 | 543 | 134.76 | 3.12 | 64.02 |

Cumulative Mediana checkpoints from the same trials show where the time
went. The YUV checkpoint includes waiting for input, depacketization,
decoding and delivery to the caller.

| Size | Publication | Engine ready | RTSP open | Playback session ready | First YUV | First RGBA |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 320×180 | IL | 3.43 | 54.72 | 80.86 | 157.17 | 161.22 |
| 320×180 | ReadyToRun | 2.66 | 35.60 | 42.28 | 63.12 | 64.65 |
| 640×360 | IL | 3.44 | 119.04 | 145.40 | 243.02 | 248.30 |
| 640×360 | ReadyToRun | 2.68 | 98.70 | 105.40 | 138.15 | 139.88 |

Mediana still starts later in the IL build and uses more peak RSS in
both configurations. With ReadyToRun its startup medians lead by 6 and
14 ms. The observed ranges overlap. A loopback test cannot predict network
latency or the wait for a keyframe on an already running stream.

### Unmodified input at 25 fps

Repeat the startup experiment without the gap. A live display can
replace pending pictures. The [64 observations](paced.csv) measure
latency to the first available image, which may have a different ordinal.
The drop count is sampled after converting and hashing that image.

| Size | Publication | Client | First available RGBA | Startup drops |
| --- | --- | --- | ---: | ---: |
| 320×180 | IL | Mediana | 185.82 (168.71–196.51) | 1 (0–2) |
| 320×180 | IL | ManagedCodecs | 113.30 (103.30–121.60) | 0 (0–0) |
| 320×180 | ReadyToRun | Mediana | 63.68 (57.70–67.97) | 0 (0–0) |
| 320×180 | ReadyToRun | ManagedCodecs | 77.86 (70.35–81.14) | 0 (0–0) |
| 640×360 | IL | Mediana | 263.76 (247.17–278.14) | 0.5 (0–2) |
| 640×360 | IL | ManagedCodecs | 185.77 (182.47–190.28) | 0 (0–0) |
| 640×360 | ReadyToRun | Mediana | 138.87 (134.77–169.33) | 0 (0–0) |
| 640×360 | ReadyToRun | ManagedCodecs | 153.94 (144.50–165.62) | 0 (0–0) |

### Continuous display

Measure [pictures 25 through 74](steady.csv) as in the
[earlier display run](../2026-12-15-rtsp-tunnel/README.md#image-verification).
Start the counters after the first 25 pictures, including those replaced
at startup. Verify the SHA-256 over every RGBA buffer against the earlier
capture for the same library. Wall time includes the camera's 25 fps pace.

| Size | Publication | Client | Wall | CPU | Allocated, MiB | Peak RSS, MiB |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| 320×180 | IL | Mediana | 2000.04 | 125.30 (114.50–128.57) | 0.59 | 60.65 |
| 320×180 | IL | ManagedCodecs | 2000.32 | 125.85 (119.53–136.93) | 1.51 | 55.59 |
| 320×180 | ReadyToRun | Mediana | 2000.91 | 108.07 (105.93–111.40) | 0.59 | 57.71 |
| 320×180 | ReadyToRun | ManagedCodecs | 2000.40 | 117.65 (111.79–129.72) | 1.51 | 56.25 |
| 640×360 | IL | Mediana | 2001.16 | 335.26 (328.94–406.08) | 0.62 | 70.53 |
| 640×360 | IL | ManagedCodecs | 2000.44 | 295.65 (291.75–302.56) | 2.72 | 69.15 |
| 640×360 | ReadyToRun | Mediana | 2001.72 | 253.06 (220.78–277.00) | 0.79 | 72.08 |
| 640×360 | ReadyToRun | ManagedCodecs | 2000.45 | 294.94 (293.58–303.35) | 2.71 | 69.88 |

All 32 runs delivered the same 50 picture ordinals. Comparing both
ReadyToRun clients, Mediana used 8% less CPU at 320×180 and 14% less at
640×360. In the IL comparison CPU costs were close at 320×180 and Mediana
used 13% more at 640×360. Managed allocations were lower for Mediana in
each pair. Peak RSS remained higher. This short interval can include
background compilation. It does not establish sustained decoder throughput.

## Audio-only live decoding

In `04770396` a single audio decoder can pull packets directly from the
open container. This removes an intermediate channel and the separate
packet producer. Video still uses a queue, preserving concurrent input
and decoding. Reconnecting sources retain the read deadline, retry
classification and shared read budget. When the frame budget permits
one PCM block, a test with alternating video and audio packets read
six packets with `3b19ac5f` and two with `04770396`. Read-ahead on the old
path depends on scheduling.

Measure the cost of scheduling when the input is already available.
This excludes network pacing. Use a Release build with tiered compilation
disabled. Pin each process to logical CPU 3 or CPUs 3 and 4. Alternate
the order of the two builds across four pairs per CPU configuration.
Each process performs one cold trial and five more trials without
restarting. [Individual timings](audio.csv) number the cold trial zero.

1. Use the [same 13,600 bytes of G.726 speech](../2026-12-15-rtsp-tunnel/README.md#individual-measurements-and-inputs)
   at 32 kbit/s in least-significant-bit-first order. Repeat the 170 complete
   packets to 1,000 packets. For packet index `i` return 80 bytes from
   `(i % 170) * 80` in an independently leased `MediaPacket` with PTS
   `160 * i` on the 8 kHz clock. Return a completed `ValueTask` for each
   packet and at EOF.
2. Register `G726DecoderFactory`. Reuse the engine and allocator. Each trial
   opens three new sessions with `OpenLivePlayback`, only audio enabled
   and a 30-second audio window to hold all 20 seconds from each session.
3. Await completion, drain with `TakeAudio`, validate each timestamp,
   hash all mono PCM16LE bytes and dispose each block and session. Include
   all three sessions in each timing. Check zero outstanding buffer bytes.

| CPUs | Trial | Version | Wall | CPU | Allocated, MiB | Peak RSS, MiB |
| ---: | --- | --- | ---: | ---: | ---: | ---: |
| 1 | Cold | `3b19ac5f` | 94.64 | 94.62 (91.96–97.31) | 3.93 | 49.82 |
| 1 | Cold | `04770396` | 76.78 | 76.78 (72.32–79.23) | 3.16 | 48.16 |
| 1 | Warm | `3b19ac5f` | 21.14 | 21.14 (18.70–27.49) | 3.87 | 49.82 |
| 1 | Warm | `04770396` | 17.84 | 17.84 (16.71–20.72) | 3.12 | 48.16 |
| 2 | Cold | `3b19ac5f` | 97.48 | 119.38 (111.53–128.02) | 3.48 | 49.57 |
| 2 | Cold | `04770396` | 73.22 | 74.36 (71.93–76.09) | 3.13 | 48.28 |
| 2 | Warm | `3b19ac5f` | 19.02 | 36.71 (31.98–46.47) | 3.41 | 49.57 |
| 2 | Warm | `04770396` | 16.98 | 17.14 (15.95–23.21) | 3.07 | 48.28 |

Warm median CPU fell by 16% on one CPU and 53% on two. Warm elapsed time
fell by 16% and 11% respectively. The new path avoids packet handoffs
between workers. Network-paced applications may see little elapsed
time difference.

All 96 trials and a linux-x64 Native AOT run produced the same 480,000
samples per trial with SHA-256
`B7941EBB8921B20115D4BECC2591684174F297EB82420E97C3008EF0B70699C2`.
For an independent check, unpack the codes low nibble first, initialize
the [ITU G.191 G.726 reference](https://github.com/openitu/STL/tree/cbacae95828179f1238967608e1b91cd515a0261/src/g726)
at each session start and compare uniform PCM. Take the reconstructed
sample before G.711 companding, saturate to signed 14-bit range and
multiply by four. The reference hash matched both builds.

A separate FFmpeg 6.1.1 decode using `-f g726le -code_size 4` differed
from that uniform PCM reference at 80,749 of 160,000 samples in one
session. The first difference was at zero-based sample 5,019. Both
Mediana versions produced identical audio across this change.
