# Secure live media

[Client API](../../../live-media.md#rtsp-cameras-over-tls) · [Performance index](../../README.md)

Measurements on Ubuntu 24.04 x64, Intel Core i5-12450H, .NET SDK 11.0.100,
Release, tiered compilation disabled. Each comparison used separate client
processes and alternated which library ran first. Interoperability with an
independent server was also checked on Native AOT.

## SRTP and SRTCP

Mediana `af458846` and `573d31c9` versus SIPSorcery 10.0.22. Both sides
used AES_CM_128_HMAC_SHA1_80 and one SSRC. Send covers in-place encryption
and authentication. Receive covers authentication, replay handling and
in-place decryption. The input size includes the RTP or RTCP header.
SRTP adds 10 bytes and SRTCP adds 14 bytes.

The table shows nanoseconds per packet. Pairs are **Mediana / SIPSorcery**.
The first timing column uses Mediana before batching AES counters and
combining short RTP authentication inputs. Allocations are managed bytes
on the processing thread. Peak RSS in MiB includes the process, runtime,
packet arrays and setup.

| Operation | Input bytes | Before, ns | Elapsed, ns | CPU, ns | Allocated, B | Peak RSS, MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Send RTCP | 28 | 647.0 | 515.8 / 547.8 | 516.1 / 548.2 | 0.00 / 88.09 | 50.12 / 60.98 |
| Receive RTCP | 28 | 697.2 | 566.0 / 554.9 | 566.4 / 555.2 | 0.00 / 88.09 | 50.20 / 62.25 |
| Send RTCP | 52 | 678.3 | 560.7 / 736.3 | 561.0 / 736.8 | 0.00 / 88.09 | 50.34 / 61.26 |
| Receive RTCP | 52 | 725.6 | 600.6 / 743.4 | 600.9 / 743.9 | 0.00 / 88.09 | 50.56 / 62.35 |
| Send RTP | 32 | 787.3 | 528.2 / 550.0 | 528.5 / 550.5 | 0.00 / 88.09 | 50.03 / 61.00 |
| Receive RTP | 32 | 803.0 | 574.0 / 586.7 | 574.4 / 587.0 | 0.00 / 88.09 | 50.38 / 62.27 |
| Send RTP | 172 | 838.5 | 724.0 / 998.5 | 723.8 / 998.9 | 0.00 / 48.09 | 50.56 / 58.95 |
| Receive RTP | 172 | 876.8 | 770.7 / 1009.2 | 770.9 / 1009.5 | 0.00 / 48.09 | 50.78 / 60.38 |
| Send RTP | 1200 | 1587.5 | 1543.7 / 4684.4 | 1544.2 / 4685.2 | 0.00 / 88.09 | 54.72 / 67.83 |
| Receive RTP | 1200 | 1593.5 | 1591.1 / 4754.8 | 1591.8 / 4756.2 | 0.00 / 88.09 | 54.84 / 69.17 |
| Send RTP | 1460 | 1783.6 | 1740.5 / 5681.2 | 1741.4 / 5682.5 | 0.00 / 88.09 | 59.83 / 72.77 |
| Receive RTP | 1460 | 1800.2 | 1773.2 / 5786.5 | 1774.0 / 5786.9 | 0.00 / 88.09 | 59.80 / 73.97 |

At 1,200 and 1,460 bytes Mediana used about a third of the time per packet.
At 28 bytes, receiving RTCP took 566 ns versus 555 ns. The short-packet
results are close enough to warrant repeating on other processors.
There was no measured allocation in the Mediana packet loops. Creating a
context still allocates keys, buffers and cryptographic providers.

### Reproduction

- Pin each process to logical CPU 2. For each size and direction, take the
  median of four process medians. Within each process discard one warm-up
  batch, then take the median of seven batches of 4 × 2,048 packets.
  Initialize a fresh context per group of 2,048. Exclude key negotiation,
  copying and preparing receive ciphertext from elapsed and CPU measurements.
  Time each group using `Stopwatch`, `Process.TotalProcessorTime` and
  `GC.GetAllocatedBytesForCurrentThread`.
- Use Mediana `SrtpSender` and `SrtpReceiver`, and SIPSorcery `SrtpHandler`
  with a local SDES offer and remote answer. Call the public RTP and RTCP
  protection methods for the selected direction. Feed the same protected
  packets to both receivers. Verify lengths inside the timed loop, accumulate
  the last output byte and compare all recovered plaintext outside the timer.
- Use version 2 and SSRC `cafebabe` in network byte order. Generate 12-byte
  RTP headers with payload type 96, sequence numbers from 65,524 modulo
  65,536 and timestamps from zero in steps of 160. For RTCP use sender
  reports with zero or one report block and an NTP high word of 160 times
  the packet ordinal. Use a synthetic input generator `new Random(20261215)`
  per process. Consume 30 bytes for the opposite direction, then fill bytes
  after offset 12 of each plaintext packet, then draw 30 bytes for each
  successive group (key followed by salt). This deterministic input is
  exclusively for comparison.
- Across 192 processes, each group of equal size and direction had identical
  counts and checksums. A separate full-byte check compared 2,000 encrypted
  RTP packets (length 13 + (101 × ordinal mod 3,584)) and 2,000 protected
  28-byte RTCP reports. All 4,000 matched in both directions, including RTP
  sequence wrap. [Regression tests](../../../../tests/Mediana.Tests/SrtpTests.cs)
  also cover [libSRTP vectors](https://github.com/cisco/libsrtp/blob/main/test/srtp_driver.c),
  corrupted tags, replay, reordering, mixed lengths and exhaustion of the index.

## G.726 playback over RTSPS

Mediana `af458846` versus ManagedCodecs.Playback 0.19.0. A loopback TLS
server supplied ordinary RTP/AVP interleaved inside TLS. Both clients
pinned the same test certificate. This measures the public playback paths
including connection setup, TLS, packet handling, decoding and stereo
PCM16 conversion. The server pace dominates elapsed time.

| Client | First PCM, ms | Total, ms | CPU, ms | Managed allocations, MiB | Peak RSS, MiB |
| --- | ---: | ---: | ---: | ---: | ---: |
| Mediana | 185.15 | 5,144.91 | 263.03 | 2.38 | 63.44 |
| ManagedCodecs | 197.70 | 5,182.01 | 388.26 | 4.55 | 70.72 |

Use FFmpeg 6.1.1 to convert
[mono speech](../../../../tests/Mediana.Tests/Data/Flac/mono-speech.flac)
to `-ar 8000 -ac 1 -c:a g726le -b:a 32k -f g726le`. Repeat complete
80-byte blocks to 1,000 packets with the SDP mapping `G726-32/8000`.
Transmit one packet every 5 ms with 160 samples each. Pin the server to
logical CPU 4 and each client to CPU 3. Report the median of four fresh
processes per library. Mediana awaits `AudioSession.ReadFrameAsync` and
duplicates mono samples. ManagedCodecs uses `LivePlayer.TakeAudio` with a
1 ms delay on empty reads and converts float stereo to signed PCM16.
Measure process allocations with `GC.GetTotalAllocatedBytes(true)`.
All eight runs returned 160,000 samples per channel with PCM16LE SHA-256
`8A010F7611399EC104E75E2AF7DA11A8C707B69138B87146FFEA13855965229A`.

## Native AOT camera interoperability

Mediana `863c6cfb`, linux-x64, MediaMTX 1.22.1 and FFmpeg 6.1.1.
Build a 15-second test source with two B-frames and 8 kHz μ-law audio.

```sh
ffmpeg -f lavfi -i testsrc2=size=320x180:rate=25:duration=15 \
  -f lavfi -i 'aevalsrc=0.25*sin(2*PI*(350*t+35*t*t)):s=8000:d=15' \
  -threads 1 -c:v libx264 -preset ultrafast -g 25 -bf 2 -c:a pcm_mulaw source.mkv
```

Publish in a loop with FFmpeg using `-re -stream_loop -1 -i source.mkv
-map 0:v -map 0:a -c copy -f rtsp -rtsp_transport tcp`. Configure
MediaMTX with optional encryption and TCP transport. Open three connections
per configuration using `RtspReader.OpenAsync`, reading packets, decoding
H.264 Annex B and decoding G.711 μ-law respectively.

| Authentication | Transport | Certificate validation | Packets | Pictures | Mono samples |
| --- | --- | --- | ---: | ---: | ---: |
| Digest | RTSPS, RTP/SAVP | SHA-256 pin | 90 | 25 | 25,600 |
| Digest | RTSPS, RTP/SAVP | System checks with the test certificate trusted by the client process | 90 | 25 | 25,600 |
| Basic | RTSPS, RTP/SAVP | SHA-256 pin | 90 | 25 | 25,600 |
| Digest | RTSP, RTP/AVP | No TLS | 90 | 25 | 25,600 |

Each 2,160,000-byte visible YUV420 sequence and each 51,200-byte PCM16
sequence matched a contiguous range of the FFmpeg decode, allowing wrap
at the end of the looping source. Adjacent video timestamps differed by
3,600 ticks at 90 kHz. Audio deltas matched the preceding block's sample
count at 8 kHz. Since these were independent connections, this check
does not measure absolute A/V synchronization.

## Two-track clock correlation

For each additional run, read **330 packets on one RTSPS connection** with
Digest and a pinned certificate. Use the fixture above. Identify each H.264
picture by its VCL NAL bytes and each audio packet by its μ-law payload.
Match each packet to its unique source PTS from FFprobe. For each track,
subtract that PTS from the output packet timestamp, in the track's clock
units modulo the loop duration. This difference was constant across every
packet of each track in all six runs, including reordered video.

After the last packet, obtain each track's `RtspReceptionInfo` and project
the saved packet timestamps through `TryGetNtpTimestamp`. Subtract the
original PTS from each projection. The difference between the two track
medians gives the audio offset relative to video.

| MediaMTX path setting | Video / audio packets per run | Audio offset in three runs, ms |
| --- | ---: | ---: |
| `useAbsoluteTimestamp: false` | 250 / 80 | +87.920, +88.043, +87.907 |
| `useAbsoluteTimestamp: true` | 248 / 82 | +0.029, +0.047, +0.111 |

All 1,980 packets matched their source bytes and had sender clock mappings.
Preserving the publisher clock kept this particular relay within 0.12 ms
of the source timing. The larger offset when replacing timestamps was
present in the mapping from the sender reports. These are transport clock
measurements. Device output latency and live presentation scheduling remain
unmeasured.
