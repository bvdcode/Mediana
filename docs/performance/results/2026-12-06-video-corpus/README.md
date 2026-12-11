# Video corpus comparison

December 6, 2026. Mediana `8f98ddee`, .NET 11 Linux x64 Native AOT, and FFmpeg
6.1.1 from Ubuntu 24.04. Both processes ran on logical CPUs 2 and 4 of an Intel
Core i5-12450H, on separate performance cores. The reference decoder was allowed
two threads and wrote frame hashes with one output thread. Mediana used its
public container and decoder API through the comparison consumer.

The timed operation opens one complete video file, decodes its selected track,
hashes native YUV planes and writes frame records. Five fresh-process pairs
alternate order. Verification uses every frame, presentation timestamp and
duration. Measurements share the host with corpus transfers.

[Measurement contract](../../README.md#measurement-contract) ·
[AV1 decoding](../../video-av1.md) · [VP8 decoding](../../video-vpx.md) ·
[Video encoding](../../video-encoding.md)

## Decode inputs

| Workload | Input | Verified output |
| --- | --- | --- |
| AV1 Main | Foreman CIF, 352 × 288, 30000/1001 fps, 8-bit 4:2:0, MP4 | All 300 frame hashes and timings match libdav1d |
| VP8 | FATE `vp8/dash_video4.webm`, 320 × 240, 25 fps, 8-bit 4:2:0 | All 812 frame hashes and timings match FFmpeg VP8 |

Source files are [Xiph Derf Foreman CIF](https://media.xiph.org/video/derf/y4m/foreman_cif.y4m)
and [the FATE VP8 stream](https://fate-suite.ffmpeg.org/vp8/dash_video4.webm).

## AV1 preparation and encoder reference

The original Foreman Y4M has SHA-256
`b0e3c35eff9fe1da91521a02eb9f0e3ef4bc5aec341ecef1567cd87f1711267b`.
Produce the AV1 input and reference encode with the following command.

```sh
taskset -c 2,4 ffmpeg -nostdin -v error -i foreman_cif.y4m -map 0:v:0 -an \
  -c:v libaom-av1 -threads 2 -cpu-used 6 -lag-in-frames 0 -g 60 -crf 30 -b:v 0 \
  -pix_fmt yuv420p foreman-av1-main8.mp4
```

The output was identical across three encodes. Its SHA-256 is
`688f1812506ae84cdbfb6b970b54ba2dc848c12792d724e4d5f0ce07f599e0ed`.
It contains 300 frames, uses 1,328,824 bytes of MP4 storage, and achieves
42.337574 dB PSNR against the Y4M source after independent decoding.

The median libaom reference used 17.99 s CPU, 12.21 s elapsed and 70.0 MB
peak RSS. The [single-core comparison with Mediana](../2026-12-10-av1-quantized-encode/README.md)
uses separate PSNR and compressed-payload calibration.

[Encoder reference runs](av1-encode-reference.jsonl)

## Corpus coverage

| Source | Workloads |
| --- | --- |
| [FATE](https://fate-suite.ffmpeg.org/) and [FFmpeg samples](https://samples.ffmpeg.org/) | Whole-file video and audio decoding, container variants and seeking |
| [AOMedia Argon](https://aomedia.org/av1-video-decoder-verification-tool/) | AV1 access units, profiles and tools with official decoded YUV digests |
| [ITU AVC](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/) and [HEVC](https://www.itu.int/wftp3/av-arch/jctvc-site/bitstream_exchange/draft_conformance/) | H.264 and HEVC profile and tool coverage |
| [Xiph Derf](https://media.xiph.org/video/derf/) and [UVG](https://ultravideo.fi/dataset.html) | Uncompressed sources for size, decoded quality and cost comparisons of encoders |

Eight single-frame AV1 Main Argon vectors verified against the official YUV
digests. The `profile0_core/streams/test60.obu` reference verified in the
original framing and after stream copy to MP4. Build `8f98ddee` rejected that
sample during segmentation decoding. The [Argon regression workload](../../../../benchmarks/Mediana.MediaComparison/README.md#argon-av1-regression)
now verifies it against libaom. Those vectors exercise conformance independently
of the timed 300-frame sequence.

## Decode results

Medians with observed minima and maxima. MB uses decimal units.

| Workload | Decoder | CPU (s) | Elapsed (s) | Peak RSS (MB) |
| --- | --- | ---: | ---: | ---: |
| `av1-decode-foreman-main8` | libdav1d | 0.481 (0.470–0.634) | 0.316 (0.309–0.383) | 58.4 (58.2–59.2) |
| `av1-decode-foreman-main8` | Mediana | 5.373 (5.337–5.432) | 5.369 (5.326–5.577) | 24.1 (22.7–24.2) |
| `vp8-decode-dash-webm` | FFmpeg VP8 | 0.436 (0.435–0.445) | 0.306 (0.283–0.341) | 56.8 (56.8–57.2) |
| `vp8-decode-dash-webm` | Mediana | 1.369 (1.332–1.419) | 1.345 (1.318–1.679) | 26.3 (24.9–26.5) |

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[AV1 run metadata](av1-decode-foreman-main8.json) ·
[VP8 run metadata](vp8-decode-dash-webm.json)

## AV1 decoder profile

A separate debugger sampling run used the same Native AOT consumer and Foreman
input. The worker stacks had 103 observations inside the AV1 decoder. The leaf
was CDEF filtering in 47 observations, motion convolution in nine and warp
prediction in eight. This identifies where to start profiling changes on the
Foreman workload. The timing table uses the runs without a debugger.
