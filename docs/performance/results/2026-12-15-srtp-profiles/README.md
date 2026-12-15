# SRTP and SRTCP protection profiles

[Packet API](../../../live-media.md#protecting-individual-rtp-and-rtcp-packets) · [Medians](measurements.csv) · [All 384 runs](runs.csv) · [Regression vectors](../../../../tests/Mediana.Tests/SrtpProfileTests.cs)

Mediana a133b5cb took less time than SIPSorcery 10.0.22 in **43 of 60** comparable packet operations. It was faster in every measured direction on 1,180-byte RTP packets. For AES-GCM the peer was faster on both RTCP sizes and on 172-byte RTP packets. These results measure protection and verification on prepared datagrams, excluding the key exchange, network and codecs.

## Elapsed time

Each pair is Mediana / SIPSorcery, in nanoseconds per packet. Sizes exclude the trailer. A dash denotes an incompatible wire size. A shorter HMAC tag applies to RTP only.

| Profile | Direction | RTCP 28 | RTCP 52 | RTP 172 | RTP 1,180 |
| --- | --- | ---: | ---: | ---: | ---: |
| AEAD_AES_128_GCM | Send | 665 / 442 | 690 / 497 | 688 / 503 | 864 / 1043 |
| AEAD_AES_128_GCM | Receive | 685 / 517 | 690 / 564 | 716 / 588 | 936 / 1054 |
| AEAD_AES_256_GCM | Send | 670 / 492 | 695 / 493 | 692 / 541 | 853 / 1101 |
| AEAD_AES_256_GCM | Receive | 671 / 552 | 700 / 587 | 717 / 667 | 911 / 1137 |
| AES_192_CM_HMAC_SHA1_32 | Send | — | — | 723 / 1007 | 1556 / 4691 |
| AES_192_CM_HMAC_SHA1_32 | Receive | — | — | 749 / 1021 | 1604 / 4743 |
| AES_192_CM_HMAC_SHA1_80 | Send | 522 / 524 | 553 / 726 | 732 / 1012 | 1580 / 4688 |
| AES_192_CM_HMAC_SHA1_80 | Receive | 561 / 546 | 600 / 728 | 769 / 1025 | 1627 / 4755 |
| AES_256_CM_HMAC_SHA1_32 | Send | — | — | 725 / 1024 | 1601 / 4810 |
| AES_256_CM_HMAC_SHA1_32 | Receive | — | — | 748 / 1033 | 1628 / 4867 |
| AES_256_CM_HMAC_SHA1_80 | Send | 522 / 544 | 546 / 732 | 719 / 1030 | 1606 / 4781 |
| AES_256_CM_HMAC_SHA1_80 | Receive | 563 / 543 | 624 / 738 | 736 / 1040 | 1622 / 4869 |
| AES_CM_128_HMAC_SHA1_32 | Send | — | — | 725 / 996 | 1551 / 4579 |
| AES_CM_128_HMAC_SHA1_32 | Receive | — | — | 745 / 1007 | 1632 / 4743 |
| AES_CM_128_HMAC_SHA1_80 | Send | 506 / 538 | 547 / 727 | 717 / 994 | 1562 / 4548 |
| AES_CM_128_HMAC_SHA1_80 | Receive | 580 / 535 | 598 / 724 | 765 / 1011 | 1587 / 4636 |
| F8_128_HMAC_SHA1_80 | Send | 773 / 697 | 814 / 919 | 925 / 1215 | 2210 / 4972 |
| F8_128_HMAC_SHA1_80 | Receive | 826 / 744 | 868 / 923 | 976 / 1192 | 2248 / 5010 |

For the original AES_CM_128_HMAC_SHA1_80 profile, `baseline` is Mediana `d7746a44`. At 1,180 bytes, send time changed from 1,545 to 1,562 ns and receive time from 1,574 to 1,587 ns. Receiving a 28-byte report changed from 557 to 580 ns. The additional profiles did not improve that case.

## CPU and memory

The CSV files include elapsed time, process CPU in nanoseconds, managed allocation per packet and process peak RSS. Mediana measured 0 bytes of managed allocation in the timed packet loops. SIPSorcery allocated 48–1,152 bytes per packet. Process peaks were 50.12–55.43 MiB for Mediana and 57.63–74.49 MiB for SIPSorcery. These measurements include the process and test buffers in RSS. They do not cover the cost of rejecting malformed traffic or the initial context allocation.

A separate test timed the direct .NET 11 `AesGcm` span calls with the same payload length and 12 bytes of associated data. Each worker ran eight batches of 16,384 calls, skipping the first. The table shows the median of three process medians in nanoseconds. The cost on short messages was close to the whole Mediana operation. Independent runs can vary, so these values cannot be subtracted from the packet timings to estimate overhead.

| AES bits | Direction | RTCP 28 | RTCP 52 | RTP 172 | RTP 1,180 |
| ---: | --- | ---: | ---: | ---: | ---: |
| 128 | Encrypt | 686 | 701 | 701 | 850 |
| 128 | Decrypt | 697 | 704 | 690 | 847 |
| 256 | Encrypt | 668 | 687 | 705 | 864 |
| 256 | Decrypt | 684 | 704 | 688 | 899 |

## Interoperability

- All nine suites matched an independent packet calculation using Python cryptography 41.0.7. Each suite covered 1,024 RTP packets and 1,024 RTCP reports. Media started at sequence 65,520, crossed rollover and included CSRCs, extensions, empty payloads and variable lengths. RTCP encryption used indices starting at one. JIT and Linux x64 Native AOT both reproduced the protected bytes and recovered every original packet.
- The [SIPSorcery handler](https://github.com/sipsorcery-org/sipsorcery/blob/4c9b48c211cbeae457d9390c174aa281a529e3b2/src/SIPSorcery/net/DtlsSrtp/SrtpHandler.cs#L139-L150) matched 2,000 RTP packets on each of the nine suites. Six suites also matched 2,000 RTCP reports each. Both implementations started at control index zero. Each endpoint decrypted the other endpoint's packets.
- **Short tags**. The three 32-bit RTP suites still require 80-bit RTCP tags under [RFC 4568 §6.2](https://www.rfc-editor.org/rfc/rfc4568#section-6.2) and [RFC 6188 §4](https://www.rfc-editor.org/rfc/rfc6188#section-4). SIPSorcery 10.0.22 returned 36 bytes for a 28-byte report in those suites. Mediana and libSRTP produced 42 bytes. These three RTCP combinations are excluded from the paired performance measurements.
- **AES-192**. The Ubuntu libSRTP 2.5.0-3build1 build using NSS gave different output for AES-192. The [libSRTP 2.5.0 derivation path](https://github.com/cisco/libsrtp/blob/v2.5.0/srtp/srtp.c#L996-L1029) selected a 46-byte input length. Zero-extending the 38-byte input to 46 bytes and using an AES-256 PRF reproduced that build's output for both AES-192 suites. Mediana and SIPSorcery matched the independent AES-192 derivation, verified against [RFC 6188 §7.4](https://www.rfc-editor.org/rfc/rfc6188#section-7.4). The same libSRTP build agreed with the independent calculation on the four other AES-CM profiles and both AES-GCM profiles.
- The independent AES-f8 calculation used the per-block recurrence and [RFC 3711 Appendix B.1](https://www.rfc-editor.org/rfc/rfc3711#appendix-B.1). AES-GCM used [RFC 7714](https://www.rfc-editor.org/rfc/rfc7714) with a 16-byte tag. Tests cover [modified tags, sequence rollover and reordering](../../../../tests/Mediana.Tests/SrtpAesGcmTests.cs) and [mixed packet sizes](../../../../tests/Mediana.Tests/SrtpTests.cs). The measured API uses encrypted RTCP with no master key identifier. Key negotiation, header extension encryption and unencrypted control traffic were outside the measurements.

## Media checks

Generate four seconds of video and speech with FFmpeg 6.1.1. Use ffprobe packet sizes to split the H.264 elementary stream into access units.

```sh
ffmpeg -f lavfi -i 'testsrc2=size=640x360:rate=25:duration=4' -c:v libx264 -threads 1 -preset veryfast -g 25 -bf 0 -x264-params 'aud=1:repeat-headers=1' -f h264 video.h264
ffprobe -v error -show_packets -show_entries packet=size -of csv=p=0 video.h264
ffmpeg -stream_loop -1 -i tests/Mediana.Tests/Data/Flac/mono-speech.flac -t 4 -ar 8000 -ac 1 -c:a pcm_mulaw -f mulaw speech.mulaw
```

For each suite, use independent traffic keys for each track. Packetize with `RtpH264Packetizer` and `RtpPacketWriter` at 90 kHz, or send 160-byte PCMU packets at 8 kHz. Reserve the selected profile's overhead inside a 1,200-byte datagram. Start at sequence 65,530 and timestamp 0xfffff800 with transport-wide extension ID 4. Protect, verify, parse and push each packet through `RtpTrackReceiver`. Check the output timestamp against the frame ordinal times 3,600 ticks for video or 160 for audio.

Each JIT and Native AOT run delivered 100 video frames across 508–511 packets per profile and 32,000 mono audio samples across 200 packets. FFmpeg decoded both the original and reassembled streams. The SHA-256 digests matched on all nine suites.

| Decoded format | SHA-256 |
| --- | --- |
| 640×360 YUV420P | `8ca881c6d228515bddd9049e09fefc98a3a561641c34d6898d25b0b7f4f2e098` |
| Mono PCM16LE | `7c3f00f0376bf00d87443ec650ffb83afeb8f33f5c1c7e2eed62c89e400023e5` |

## Measurement protocol

Linux x64, Intel Core i5-12450H, .NET 11.0.100 SDK, runtime 11.0.0, Release, runtime async on. Pin each process to CPUs 2 and 4 with `DOTNET_PROCESSOR_COUNT=2` and `DOTNET_TieredCompilation=0`. The comparison package was SIPSorcery 10.0.22. The Native AOT verification executable referenced Mediana alone.

1. Open one sender or receiver per repetition. Use the profile-specific Mediana constructor and SIPSorcery's SDP crypto description with the corresponding name. Use a distinct outbound and inbound key. Set SSRC to 0xcafebabe. Use 2,048 media packets starting at sequence 65,524 or 2,048 sender reports. Use payload type 96, a 12-byte header and timestamps increasing by 160 for media. Control packets have zero or one reception report block. Fill the payload deterministically with .NET Random seed 20261215.
2. Reuse packet arrays and prepare each batch before starting the clock. For receive measurements, supply Mediana-protected packets to both readers. Measure in-place processing, count, size and accumulation of the last output byte. Check every recovered byte outside the timer. Record elapsed time with Stopwatch, CPU with Process.TotalProcessorTime and allocation with GC.GetAllocatedBytesForCurrentThread. Read Process.PeakWorkingSet64 at the end.
3. Use one warm-up batch and seven measured batches of two repetitions each. Take the median per metric, then the median across three shuffled process rounds. The eight baseline cases bring the total to 128 processes per round. The checksum covers all 32,768 packets per process, including warm-up. Counts, lengths and checksums agreed in every matched group.
