# Additional performance reports

[Performance index](README.md) · [Measurement contract](methodology.md) · [Managed library comparisons](managed.md)

## Baseline series

The [December whole-file comparison](results/2026-12-01-refresh/README.md)
repeats 32 workloads with Mediana `9e51f1fb`. The two
[short December H.264 runs](results/2026-12-01-h264/README.md) use `47003aa3`.
The [cold HLS runs](results/2026-12-01-hls/README.md) use `7f447bdb` and
include a separate 1080×1920 result from two retained pairs. These reports
use an Intel Core i5-12450H with Ubuntu 24.04 x64 and .NET 11.

## Video codecs and transcoding

- [H.264 decoding, encoding and transcoding](reports-avc.md)
- [AV1 reports](reports-av1.md)
- [HEVC, VP8, VP9, MPEG and MJPEG](reports-video.md)

## Streaming

| Workload | Compared with | Results |
| --- | --- | --- |
| HLS VOD transport rates and preflight | 255 measured outputs, full and sparse plans | [Peak and average rates, AAC timing and packet checks](results/2026-12-17-hls-vod/README.md) |
| Matroska HLS size screening | Packet bounds and written MPEG-TS segments | [Cue estimates, source reads and byte limits](results/2026-12-16-hls-cue-sizes/README.md) |
| Deferred MKV and AVI video seeks, HLS VOD | Complete packet indexes and FFmpeg playback | [Opening cost, request count, memory and segment validation](results/2026-12-15-hls-seek/README.md) |
| Growing MPEG-PS downloads | PLMpegSharp, FFmpeg and earlier Mediana | [Replay during loading, block sizes and retained memory](results/2026-12-15-growing-input/README.md) |
| Seeking within a buffered MPEG-PS prefix | PLMpegSharp, FFmpeg and full-file Mediana | [Frame selection, audio and playback costs in JIT and Native AOT](results/2026-12-19-buffered-ps-seeking/README.md) |
| Short sequential MPEG-PS reads | PLMpegSharp, FFmpeg and earlier Mediana | [Read sizes, delayed input and packet timing in JIT and Native AOT](results/2026-12-15-ps-short-reads/README.md) |
| Sequential MPEG-PS packet inspection | PLMpegSharp, FFmpeg and earlier Mediana | [Scoped views, packet ownership and short reads](results/2026-12-15-pes-reads/README.md) |
| Forward MPEG-PS playback | PLMpegSharp, FFmpeg and earlier Mediana | [Startup bytes and clocked playback](results/2026-12-15-ps-streaming/README.md) |
| Clocked playback, frame selection and track switching | PLMpegSharp, FFmpeg and earlier Mediana | [Variable timing, seek accuracy, cold startup and memory](results/2026-12-15-playback-controls/README.md) |
| Matroska audio startup and sequential throughput | ManagedCodecs.Containers 0.19.0 and earlier Mediana | [Thirteen inputs, MPEG audio decoding and memory](results/2026-12-15-matroska-audio/README.md) |
| Sequential and indexed Matroska and WebM input | ManagedCodecs.Containers 0.19.0 and earlier Mediana | [Seven inputs, packet timing, allocated memory and playback](results/2026-12-15-webm-index/README.md) |
| Indexed WebM input and file or live output | ManagedCodecs.Containers 0.19.0 and earlier Mediana | [Packet reads, recording, audio trim and independent playback](results/2026-12-15-webm/README.md) |
| Nine SRTP and SRTCP profiles | SIPSorcery 10.0.22, libSRTP 2.5.0 and separate RFC checks | [Packet costs, encrypted media and interoperability](results/2026-12-15-srtp-profiles/README.md) |
| Secure RTP and camera playback | SIPSorcery 10.0.22 and ManagedCodecs.Playback 0.19.0 | [Packet costs, G.726 playback and Native AOT interoperability](results/2026-12-15-srtp/README.md) |
| RTSP over HTTP and HTTPS | ManagedCodecs.Playback 0.19.0, GStreamer 1.24.2 and FFmpeg 6.1.1 | [Startup, G.726 audio and H.264 display](results/2026-12-15-rtsp-tunnel/README.md) |
| Live playback startup and audio scheduling | ManagedCodecs.Playback 0.19.0 and Mediana `3b19ac5f` | [Cold H.264 with ReadyToRun and audio-only decoding](results/2026-12-15-live-start/README.md) |
| Repeated six-second MKV to MPEG-TS transcodes | Reopening the input versus using one indexed session | [Source bytes, seeks, CPU and elapsed time](results/2026-12-05-matroska-indexed-intervals/README.md) |
| On-demand HLS | Mediana builds and buffer configurations | [HLS interval requests](../hls-on-demand.md#encoding-aac-audio) |

## Audio

| Workload | Compared with | Results |
| --- | --- | --- |
| AAC block padding, delayed SBR headers and APEv2 trailers | ManagedCodecs 0.19.0, FFmpeg 6.1.1 and earlier Mediana | [64 distinct inputs, 30 seeks, waveform checks and Native AOT timing](results/2026-12-20-aac-coverage/README.md) |
| AAC spectral decoding and SIMD transforms | ManagedCodecs 0.19.0 and earlier Mediana | [JIT and Native AOT on 22 timed files and 24 waveform checks](results/2026-12-20-aac-simd/README.md) |
| AAC analysis and synthesis by core | ManagedCodecs 0.19.0 and earlier Mediana | [JIT and Native AOT on 19 timed files and 21 waveform checks](results/2026-12-19-aac-filterbank/README.md) |
| AAC synthesis and stereo on 128-bit SIMD | ManagedCodecs 0.19.0 and earlier Mediana | [Native AOT and JIT on 15 timed inputs, vector dispatch and output checks](results/2026-12-19-aac-portable/README.md) |
| AAC session startup, phase processing and silent bands | ManagedCodecs 0.19.0, FFmpeg 6.1.1 and earlier Mediana | [JIT and Native AOT results on 21 verification inputs and 12 timed inputs](results/2026-12-19-aac-startup/README.md) |
| HE-AAC synthesis, stereo startup and six-patch SBR | ManagedCodecs 0.19.0, FFmpeg 6.1.1 and earlier Mediana | [17 inputs, timing, CPU, memory and waveform checks](results/2026-12-19-he-aac/README.md) |
| HE-AAC v1 and v2, AAC-LC controls | ManagedCodecs 0.19.0 and earlier Mediana | [Full decode, startup, CPU, memory and sample identity](results/2026-12-15-he-aac/README.md) |
| ADTS and M4A input, AAC-LC, HE-AAC and parametric stereo | ManagedCodecs 0.19.0 and earlier Mediana | [Full-file decoding, seek, memory and sample checks](results/2026-12-15-aac-files/README.md) |
| MP3 encoding, two 30-second stereo inputs at 192 kbit/s | FFmpeg 6.1.1 with libmp3lame | [CPU, elapsed time, peak RSS, size and SNR](results/2026-12-01-mp3/README.md) |
| AAC-LC encoding on ten audio inputs | 3GPP TS 26.410 reference AAC core | [Actual bitrate and decoded SNR](../aac-reference-comparison.md#numeric-results) |
| ALAC encoding to M4A on FATE and FFmpeg Samples | FFmpeg 6.1.1 ALAC | [Exact PCM, payload sizes and complete process measurements](results/2026-12-10-alac-encode/README.md) |
| DTS Core 4.0 and 5.1 decoding from Matroska | FFmpeg 6.1.1 DTS and Mediana before vectorized synthesis | [Full-track PCM, profile and performance](results/2026-12-10-dts-core-synthesis/README.md) |
| FLAC-in-Ogg decoding to native PCM | FFmpeg 6.1.1 and Mediana before table-driven CRC | [Chained links, exact PCM, CPU and peak RSS](results/2026-12-10-ogg-flac/README.md) |
| FLAC encoding into Ogg from 16-bit and 24-bit PCM | FFmpeg 6.1.1 FLAC and Mediana prior to packet-code optimization | [Exact PCM, payload sizes and paired measurements](results/2026-12-10-flac-ogg-encode/README.md) |
| Native FLAC encoding and decoding on four FATE and FFmpeg Samples tracks | FFmpeg 6.1.1 FLAC | [Exact PCM, speaker layout, packet clocks, size and performance](results/2026-12-12-flac-native/README.md) |
| FLAC linear prediction and vectorized residual coding | FFmpeg 6.1.1 and previous Mediana builds | [Exact PCM, file size, CPU profile and complete encode and decode runs](results/2026-12-12-flac-linear-prediction/README.md) |
| Welch-windowed FLAC prediction on six complete tracks | FFmpeg 6.1.1 and Mediana before windowing | [Reference parameter checks, compression, exact PCM and process timing](results/2026-12-12-flac-welch/README.md) |
| FLAC bit and Rice code reading | FFmpeg 6.1.1 and Mediana before word reads | [Six Ogg PCM comparisons and native FLAC coverage](results/2026-12-10-flac-word-reader/README.md) |
| Native FLAC with leading and trailing ID3 | FFmpeg 6.1.1 FLAC | [Original-file coverage and native PCM comparisons](results/2026-12-10-flac-id3-framing/README.md) |
| Historical FLAC-in-Ogg | FFmpeg 6.1.1 FLAC | [Full-track performance, packet clocks and seeking](results/2026-12-10-ogg-flac-legacy/README.md) |

## Drawing, rendering and compression

| Workload | Compared with | Results |
| --- | --- | --- |
| AVIF still images, color and alpha grids, and UVG 4K | libavif 1.4.2 with dav1d and the initial Mediana implementation | [FATE coverage, full RGBA comparisons and performance](results/2026-12-10-avif-fate/README.md) |
| Drawing, 111 text, table and vector workloads | ImageSharp 4.1.3, ImageSharp.Drawing 3.1.3 and Fonts 3.2.0 | [CPU, elapsed time, managed allocations and peak RSS](../../benchmarks/Mediana.DrawingComparison/results/2026-12-01/README.md) |
| SVG and TGS preview rendering | Mediana builds before and after drawing and Gaussian filter changes | [SVG and TGS](../../benchmarks/Mediana.VectorBenchmarks/RESULTS.md) · [Gaussian filters](../../benchmarks/Mediana.VectorBenchmarks/GAUSSIAN-RESULTS.md) |
| 3D rendering of six STL, OBJ and 3MF models | Render.NET at `8d2a437` | [CPU, elapsed time, managed allocations, peak RSS and identical RGBA output](results/2026-12-01-refresh/README.md#mesh-rendering-vs-rendernet) |
| Rotating 3D models | Mediana builds with different depth, normal and ambient occlusion implementations | [Per-frame timings and quality](../mesh-performance.md#repeated-rendering-during-model-rotation) |
| PNG, TIFF, PDF Flate and runtime migration | Mediana compression paths and .NET 10/11 builds | [Compression](../compression-performance.md#before-and-after) · [.NET 11](../dotnet11.md#before-and-after-measurements) |
