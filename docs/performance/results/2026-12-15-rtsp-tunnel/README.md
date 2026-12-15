# RTSP over HTTP and HTTPS

[API and trust settings](../../../live-media.md#rtsp-through-http-or-https) · [Performance index](../../README.md)

Mediana `cb203dd6` introduced HTTP tunneling. Mediana `54c10e8b` also
disables Nagle's algorithm for RTSP control sockets. The reference client
was ManagedCodecs.Playback 0.19.0 with `RtspSource.HttpTunnel` enabled.
Both clients received the same G.726-32 packets over loopback. The client
returned stereo PCM16 through the [same playback paths and conversion
rules](../2026-12-15-srtp/README.md#g726-playback-over-rtsps).

## Startup and repeated opening

Median milliseconds to the first PCM block. Each opening used a new
connection pair, a new player or engine and a new decoder. A cold opening
includes JIT and protocol initialization after entering the client method.
A repeated opening keeps the process alive. Both tests include TLS
negotiation for HTTPS.

| Run | Transport | Mediana before | ManagedCodecs first series | Mediana after | ManagedCodecs second series |
| --- | --- | ---: | ---: | ---: | ---: |
| Cold | HTTP | 122.23 | 134.10 | 135.84 | 141.67 |
| Cold | HTTPS | 229.14 | 206.09 | 210.06 | 215.95 |
| Repeated | HTTP | 0.60 | 1.40 | 0.64 | 1.40 |
| Repeated | HTTPS | 45.53 | 4.95 | 4.82 | 4.99 |

The first cold HTTPS request reached the server a median of 41.01 ms after
the POST header in the first Mediana series and 4.26 ms after it in the
second. With the process warm, that specific interval was about 0.03 ms
in both series. The full opening still included connection setup, other
writes and the TLS handshakes. Plain HTTP showed no consistent improvement.
Small differences between clients vary across runs.

Use six fresh processes per client and transport for cold opening. For
repeated opening, run two processes per client and transport with 12
openings each, discarding the first opening in each process. Alternate
the client order between pairs. Send 20 packets per opening. All 3,200
samples per channel produced the same PCM16LE SHA-256
`47261A5C734E30C14AE31AFE4976D2852B606B03EAC5BE981A6D3B18E43C3785`.

## Paced speech

Use Release on Ubuntu 24.04 x64, Intel Core i5-12450H and .NET SDK
11.0.100. Disable tiered compilation. Pin the client to logical CPU 3
and the server to CPU 4. Send 1,000 packets at 5 ms intervals per run, carrying
20 seconds of speech in about five seconds. Include opening, decoding,
conversion to stereo, hashing and disposal. Take the median of four fresh
processes per client and transport. Wall time includes pacing. CPU and
peak RSS cover the client process. Managed allocations use the change in
`GC.GetTotalAllocatedBytes(true)` for the operation.

| Transport | Client | First PCM, ms | Total, ms | CPU, ms | Managed allocations, MiB | Peak RSS, MiB |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| HTTP | Mediana | 129.37 | 5,090.84 | 196.40 | 1.47 | 55.56 |
| HTTP | ManagedCodecs | 132.48 | 5,118.42 | 312.94 | 3.64 | 62.48 |
| HTTPS | Mediana | 195.23 | 5,154.14 | 278.22 | 2.38 | 64.07 |
| HTTPS | ManagedCodecs | 200.44 | 5,184.20 | 399.54 | 4.57 | 70.79 |

All 16 runs produced 160,000 samples per channel with PCM16LE SHA-256
`8A010F7611399EC104E75E2AF7DA11A8C707B69138B87146FFEA13855965229A`.
Mediana used 37% less client CPU over HTTP and 30% less over HTTPS.
The comparison includes the cost of waiting for audio. Mediana awaits
`ReadFrameAsync`. The ManagedCodecs consumer waits 1 ms after an empty
`TakeAudio` poll. These numbers describe the applications end to end.

For reproduction, use the [speech fixture and command](../2026-12-15-srtp/README.md#g726-playback-over-rtsps)
and repeat complete 80-byte blocks. Accept a paired HTTP/1.0 GET and POST
on `/g726` with matching `x-sessioncookie` values. Return status 200 with
`application/x-rtsp-tunnelled` on GET. Decode each RTSP request from Base64
on POST. Reply on GET with the original CSeq, advertise an aggregate
presentation and one `trackID=0` with payload 96 mapped to `G726-32/8000`.
Use the client's negotiated interleaved channels. After PLAY, start RTP
sequence numbers at 60000 and timestamps at 574996. Advance 160 ticks per
packet on SSRC 5311. For HTTPS, pin the same loopback certificate in both
clients.

## Direct and tunneled camera playback

Use GStreamer RTSP Server 1.24.2 on loopback with a separate media pipeline
per client. Serve the [H.264 and μ-law source](../2026-12-15-srtp/README.md#native-aot-camera-interoperability)
with two B-frames at `/av`.

```text
filesrc location=source.mkv ! matroskademux name=d
d.video_0 ! queue ! rtph264pay name=pay0 pt=96 config-interval=1
d.audio_0 ! queue ! rtppcmupay name=pay1 pt=0
```

Check plain TCP, HTTP, TLS and HTTPS with Release JIT (`cb203dd6`) and
linux-x64 Native AOT (`54c10e8b`). Use separate connections for packet
reading, sequential video decoding and sequential audio decoding. Each
configuration returned 90 packets in the packet test. The first 25
320×180 YUV420P pictures and 25,600 PCM16 mono samples matched FFmpeg
6.1.1 byte for byte, starting at the first picture and sample. Video
timestamps advanced by 3,600 ticks at 90 kHz. Audio timestamps advanced by
the previous block's sample count at 8 kHz. Separate connections verify
per-track timing only. FFprobe also identified H.264 and PCM μ-law through
the HTTP endpoint.

## Video display

A live display can replace a pending frame before the application takes
it. To compare the same pictures, use an independent, video-only GStreamer
pipeline per opening. Remove the audio branch above. Encode two clips
without B-frames using FFmpeg 6.1.1.

```sh
ffmpeg -f lavfi -i testsrc2=size=320x180:rate=25:duration=8 \
  -threads 1 -c:v libx264 -preset ultrafast -bf 0 -g 25 \
  -color_range tv -colorspace smpte170m baseline320.mkv
ffmpeg -f lavfi -i testsrc2=size=640x360:rate=25:duration=8 \
  -threads 1 -c:v libx264 -preset veryfast -profile:v main -bf 0 -g 25 \
  -color_range tv -colorspace smpte170m main640.mkv
```

Use HTTP for 320×180 and HTTPS for 640×360. Run both libraries in the same
Release executable, one process per measurement. Rotate all three consumers
over three runs. Pin the client and server as in the speech test.

- Mediana poll uses `OpenLivePlayback` and `TakeLatest`.
- Mediana await uses `OpenLivePlayback` and `ReadLatestAsync`.
- ManagedCodecs poll uses `LivePlayer.TakeLatest` and `Return`.

Both polling loops delay 1 ms before each call. Convert Mediana frames
directly into one reusable RGBA32 buffer with `PackedRgbWriter.Write`
and limited-range BT.601. ManagedCodecs supplies RGBA32. Hash every
measured frame in both cases. Record the time to first RGBA from before
opening the client, and count replaced or skipped frames among the first
25 pictures. Reset CPU, elapsed time and allocation counters after those
25, including any dropped pictures. Measure pictures 25–74 inclusive
(zero-based). Peak RSS includes startup. Timed runs retain no frame copies.

The video measurements use Mediana `54c10e8b` and ManagedCodecs.Playback
0.19.0. Tiered and JIT use .NET 11 with `DOTNET_TieredCompilation` set to
1 and 0 respectively. AOT uses a shared linux-x64 executable published with
`PublishAot=true`, reference compatibility checks and linker warnings as
errors. Each runtime has separate medians. CPU includes hashing, any
background compilation and waiting overhead during the measured interval.
Ranges in parentheses give the minimum and maximum CPU observations.

| Runtime | Clip transport | Client | First RGBA, ms | Startup drops | Wall, ms | CPU, ms | Allocated, MiB | Peak RSS, MiB |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Tiered | HTTP | Mediana poll | 178.54 | 2 | 2,000.29 | 122.41 (122.36–130.89) | 0.59 | 60.78 |
| Tiered | HTTP | ManagedCodecs poll | 107.73 | 0 | 1,999.75 | 127.73 (127.14–138.14) | 1.51 | 55.82 |
| Tiered | HTTP | Mediana await | 181.54 | 2 | 2,000.31 | 73.95 (73.75–75.63) | 0.29 | 60.25 |
| Tiered | HTTPS | Mediana poll | 253.87 | 0 | 2,001.05 | 337.82 (318.89–406.36) | 0.63 | 70.79 |
| Tiered | HTTPS | ManagedCodecs poll | 184.45 | 0 | 2,001.52 | 302.68 (298.86–303.93) | 2.71 | 69.38 |
| Tiered | HTTPS | Mediana await | 274.45 | 2 | 2,000.59 | 288.11 (284.90–362.99) | 0.36 | 71.34 |
| JIT | HTTP | Mediana poll | 392.40 | 6 | 1,999.16 | 88.05 (79.72–90.11) | 0.61 | 61.31 |
| JIT | HTTP | ManagedCodecs poll | 250.27 | 2 | 1,999.93 | 86.31 (82.36–88.27) | 1.51 | 66.35 |
| JIT | HTTP | Mediana await | 342.10 | 2 | 1,999.81 | 38.01 (37.92–38.93) | 0.28 | 60.82 |
| JIT | HTTPS | Mediana poll | 504.65 | 5 | 2,000.31 | 157.67 (147.88–174.21) | 0.64 | 71.51 |
| JIT | HTTPS | ManagedCodecs poll | 392.76 | 0 | 2,000.24 | 152.05 (150.55–166.19) | 2.74 | 80.14 |
| JIT | HTTPS | Mediana await | 465.19 | 1 | 2,000.43 | 94.42 (93.51–97.78) | 1.00 | 71.45 |
| AOT | HTTP | Mediana poll | 4.03 | 0 | 1,999.97 | 77.31 (76.90–80.41) | 0.61 | 23.76 |
| AOT | HTTP | ManagedCodecs poll | 4.43 | 0 | 1,999.97 | 74.12 (68.53–79.01) | 1.52 | 25.21 |
| AOT | HTTP | Mediana await | 4.26 | 0 | 2,000.13 | 28.51 (27.11–28.56) | 0.28 | 23.51 |
| AOT | HTTPS | Mediana poll | 47.88 | 0 | 2,000.53 | 151.30 (142.83–151.46) | 0.66 | 31.11 |
| AOT | HTTPS | ManagedCodecs poll | 48.34 | 0 | 2,000.58 | 143.85 (141.61–146.05) | 2.75 | 36.46 |
| AOT | HTTPS | Mediana await | 48.58 | 0 | 2,000.39 | 103.08 (101.35–107.64) | 0.36 | 30.70 |

All 54 timed runs produced the same 50 picture ordinals without a drop
in the measured interval. With the same polling pattern, Mediana used
less managed memory in all six pairs. CPU ranges overlap in several
pairs. With tiering enabled, Mediana's median CPU was 4% lower at 320×180
and 12% higher at 640×360. The first picture took about 70 ms longer on
both clips. The JIT startup gap and differences in peak RSS depend on the
runtime. In Native AOT both clients started within 1 ms of each other by
median, with no startup drops.

Awaiting a new Mediana picture lowered median CPU by 15–63% compared with
polling the same library every millisecond. A display with its own render
tick may already poll much less frequently. Source pacing accounts for
the two-second wall time. This test measures display cost at 25 fps.
For B-frames delivered in bursts, the two players returned different
subsets of pictures at startup. The sequential camera test above verifies
all 25 B-frame stream pictures in order.

### Image verification

Capture RGBA in separate runs. Identify the closest FFmpeg reference
picture among the first 110 by the sum of squared RGB differences at
every 389th pixel. All four captures matched consecutive pictures 25–74
and all alpha bytes were 255. Check SHA-256 over all 50 RGBA buffers
against those captures in every timed run.

| Clip | Client | RGBA SHA-256 |
| --- | --- | --- |
| baseline320 | Mediana | `8D69D6998F2DDA2E62879C01F1AC562883377A07DE2F0B5F9A658CC5C05A1E73` |
| baseline320 | ManagedCodecs | `AB831162D8D0F08C1856D124145FD8759E7289E1BB4D4293FDF4B5784AB2725E` |
| main640 | Mediana | `580C8398B3FD9C2B368436C03DA6E708ACBF86A11FA678C2CF9922BE1BA2B06B` |
| main640 | ManagedCodecs | `359B0535EBD9779AE6E73A197EE13F5CA1481A011519F71D344E0EE102BF7D8E` |

Compute PSNR over all RGB components with two references. Both use FFmpeg's
decoded YUV420P. For the first, use FFmpeg's RGBA conversion with
`scale=in_color_matrix=bt601:in_range=tv:flags=neighbor+bitexact`.
For the second, independently expand each chroma sample across its 2×2
block. Apply the following equations in double precision, multiply by
255, round to nearest even and clip to [0, 255].

```text
Y = (Ycode - 16) / 219
R = Y + 2 × (1 - 0.299) × (Cr - 128) / 224
B = Y + 2 × (1 - 0.114) × (Cb - 128) / 224
G = (Y - 0.299 × R - 0.114 × B) / 0.587
```

| Clip | Client | FFmpeg RGBA, dB | Double precision, dB | Largest channel error vs double |
| --- | --- | ---: | ---: | ---: |
| 320×180 | Mediana | 48.59 | 112.72 | 1 |
| 320×180 | ManagedCodecs | 49.68 | 52.68 | 2 |
| 640×360 | Mediana | 48.66 | 110.96 | 1 |
| 640×360 | ManagedCodecs | 50.18 | 53.29 | 2 |

ManagedCodecs reproduced the FFmpeg RGB conversion more closely.
Mediana differed from the double-precision calculation in three components
at 320×180 and 18 components at 640×360. The choice of conversion affects
these measurements even with the same decoded YUV input.

### Individual measurements and inputs

[Audio observations](audio.csv) · [Video observations](video.csv)

The audio series commit identifies the Mediana build in each pair.
ManagedCodecs.Playback stays at 0.19.0 throughout. Both CSV files give
allocations and peak RSS in bytes. Repeated openings share a process high
water mark. Video `first_ms` and `startup_drops` cover startup separately
from the 50-picture measurement.

| Input | SHA-256 |
| --- | --- |
| Mono speech FLAC | `4d7ae6af691c8cb4cae58d4899c3cf05d0141de4553e7155e4c967af52e3c651` |
| G.726-32, first 170 complete packets | `93ad848aa7ce321e0b6c9c644521a6e283bf1a8d879b96bebe54615c9febf64a` |
| Camera H.264 with B-frames | `b7e3d598cabfd9bb26a6ec562c62031f8d66cd5dabffa0f7f24954c28600a470` |
| Display H.264 320×180 | `ebd8eb6abacd45fcc175e34bb0acb0621460295a36d1539ccf2f238f658f5e22` |
| Display H.264 640×360 | `05111ff4c9288e0fb85b19b828284ddcd9174dd36b233e363e15e484788bbaff` |

For H.264 hash the elementary bytes from FFmpeg with
`-map 0:v -c copy -bsf:v h264_mp4toannexb -f h264 -`.
