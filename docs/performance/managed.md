# Managed media library comparisons

[Video](../video-guide.md) · [Audio](../audio-guide.md) · [Playback](../playback.md) · [Live media](../live-media.md) · [Measurement contract](methodology.md)

Each row links to the input set, build and measurement procedure for that operation. Results apply to the Mediana revision in the linked report. Compare elapsed time only within a row. Opening a seekable source, visiting compressed packets and presenting decoded pictures exercise different parts of a player.

## ManagedCodecs 0.19.0

The reference packages cover containers, H.264, AAC and playback. Timed file reads below use preloaded data.

| Operation | Output checks | Result and limits |
| --- | --- | --- |
| [AVI H.264 seek](results/2026-12-15-avi/packet-delivery.md#seeking-to-the-same-picture) | Same visible YUV bytes and timestamps on seven targets without B pictures | Mediana reached every target sooner. A [complete packet pass](results/2026-12-15-avi/packet-delivery.md#complete-packet-pass) took 1.17–2.23 times as long on seven of nine AVI inputs. |
| [MXF indexed access](results/2026-12-15-mxf/indexed-body.md) | Compressed packets from recorded OP1a and control files | Full reads took 16–21% less time on two AVC recordings. Opening alone took 32–41% longer. The OP-Atom control took 28% longer to read. |
| [Matroska and WebM](results/2026-12-15-matroska-audio/README.md) | Packet hashes, laced AAC, Opus, Vorbis, VP8, VP9, AV1 and AVC | Sequential reading took 15.8–48.4% less time on seven combined audio and video inputs. The six short audio files took 0.6–7.3 µs longer. [Index construction](results/2026-12-15-webm-index/README.md) and [WebM recording](results/2026-12-15-webm/README.md#recording) have separate checks. |
| [AAC file coverage](results/2026-12-20-aac-coverage/README.md) | 51 of 64 distinct FFmpeg-decodable inputs completed, including all 48 completed by ManagedCodecs. Two mono inputs differ from FFmpeg in output channel count. | On four newly covered files, warm Native AOT decoding took 6.7–9.8% less time for M4A and 1.6–2.9% more for ADTS. |
| [AAC file decoding and seeking](results/2026-12-15-aac-files/README.md#audio-and-seeking-checks) | Matching compressed payloads, rates, channel counts and 13,322 frames on 22 inputs. Mediana covered 154 requested sample positions. | [Full decoding on a separate set of 22 files](results/2026-12-20-aac-simd/README.md) took 2.3–13.8% less time by core and runtime. First output with JIT took 29–33% longer. |
| [Live video display](results/2026-12-15-live-start/README.md#continuous-display) | Same 50 picture ordinals in 32 trials | ReadyToRun used 8% less client CPU at 320×180 and 14% less at 640×360. The IL build used 13% more at 640×360. |
| [RTSP over HTTP and HTTPS](results/2026-12-15-rtsp-tunnel/README.md#paced-speech) | Identical PCM16 from paced G.726 on loopback | Client CPU was 37% lower over HTTP and 30% lower over HTTPS. The server and client ran on separate logical CPUs. |

## SIPSorcery 10.0.22

| Operation | Output checks | Result and limits |
| --- | --- | --- |
| [VP8 packet encoding](results/2026-12-15-vp8-encode/README.md) | Eight progressive I420 sequences compared by decoded YUV PSNR | 1.45–3.70 times the throughput with fewer output bytes, lower CPU time, peak working set and allocations on all eight. |
| [Camera input conversion](results/2026-12-15-camera-input/README.md#direct-conversion) | RGB, BGR and NV12 paths including odd dimensions | RGB chroma sampling differs. The 641×359 NV12 case also exposes a stride difference. Timings with unequal output cannot establish a speed lead at equal quality. |
| [SRTP and SRTCP packet processing](results/2026-12-15-srtp-profiles/README.md) | Only interoperable packet operations enter the timing comparison | Mediana took less time in 43 of 60 cases, including all measured 1,180-byte RTP operations. SIPSorcery led on 172-byte RTP and both RTCP sizes with AES-GCM. |

## PLMpegSharp

The reference uses [revision 036a8acb](https://github.com/Justin113D/PLMpegSharp/tree/036a8acbd1ee684d11a1bafce15fbb26e1acbd94).

| Operation | Output checks | Result and limits |
| --- | --- | --- |
| [MPEG-PS packet access](results/2026-12-15-ps-short-reads/README.md) | Six inputs with short source reads | With a 4 KiB cap the six-file total took 5.5% less time in JIT and 3.6% less in Native AOT. Two individual AOT cases took longer. |
| [Growing input and rewind](results/2026-12-15-growing-input/README.md) | Compare packet order, length, stream and available PTS across two rewinds | Lower elapsed time on all 24 combinations of input, write size and runtime. The margin depends on client buffering and write size. |
| [MPEG-1 video and MP2 playback](results/2026-12-15-playback-controls/README.md) | Four program streams with changing audio lead | Warm JIT processed the requested interval 2.57–3.52 times as fast. Output counts agree, but reconstruction differs. The report includes separate signal checks against FFmpeg. |
| [Seeking in a retained prefix](results/2026-12-19-buffered-ps-seeking/README.md) | Mediana matched complete-file picture bytes and timestamps on 102 of 102 requests per runtime | The retained prefix contained just under half the input. The reference expects a complete file, so these results cover correctness only. |

These measurements do not establish feature parity for complete SIP or WebRTC calls, physical capture and playback devices, game engine integrations or wide-area networks. Validate those applications end to end before extrapolating from packet or loopback measurements.
