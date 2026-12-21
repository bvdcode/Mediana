# H.264 performance reports

[Performance index](README.md) · [All reports](reports.md)

| Workload | Compared with | Results |
| --- | --- | --- |
| On-demand HLS across gaps in 5472×3648 H.264 AVI | Mediana.Auto 0.1.98 | [Forward skips, cold seeks, input bytes, memory and transport clocks](results/2026-12-20-avi-forward/README.md) |
| Complete 30-minute H.264 Baseline/CAVLC transcode with residual masks | FFmpeg 6.1.1 / libx264 `veryfast` | [Three complete pairs, CPU, peak RSS, transport size, PSNR and clocks](results/2026-12-10-sustained-avc-cavlc/README.md) |
| Raw H.264 Main and High encoding on Xiph and UVG | FFmpeg 6.1.1 / libx264 `veryfast` | [Separate PSNR and payload-size calibrations, CPU, time, peak RSS and SSIM](results/2026-12-10-avc-corpus-encode/README.md) |
| Complete MKV to faststart MP4 with adaptive H.264 and AAC | Mediana 0.1.75 and FFmpeg/libx264 `veryfast` at matched PSNR | [Elapsed time, CPU, peak RSS, file size and decoded quality](results/2026-12-04-mp4-adaptive/README.md) |
| 5472×3648 H.264 AVI decode and sequential 720p MPEG-TS output | Mediana before and after decoder changes, plus FFmpeg 6.1.1 for decoding | [Elapsed time, CPU, peak RSS, decoded hashes and segment clocks](results/2026-12-05-avi-6k/README.md) |
| 5472×3648 H.264 AVI decode under three seconds and sequential 720p MPEG-TS output | Previously optimized Mediana and FFmpeg 6.1.1 for decoding | [CAVLC and SIMD timing, peak RSS and output checks](results/2026-12-05-avi-3s/README.md) |
| H.264 CAVLC coefficient run placement in AVI | Mediana before and after grouped run placement, plus FFmpeg 6.1.1 | [Decode timing, CPU, peak RSS and MPEG-TS checks](results/2026-12-05-h264-cavlc-runs/README.md) |
| H.264 CAVLC coefficient parsing and inverse reconstruction | Mediana before and after direct coefficient reads, plus FFmpeg 6.1.1 | [Decode time by resolution, CPU, peak RSS and MPEG-TS checks](results/2026-12-05-h264-coefficient-windows/README.md) |
| H.264 CABAC decode, 180 seconds and 4,323 YUV frames | FFmpeg 6.1.1 | [CPU, elapsed time, peak RSS and frame hashes](../h264-cabac-performance.md#sustained-external-decoder-comparison) |
| H.264 CABAC encode, 720p and 1080p across 12 clips | FFmpeg 6.1.1 with libx264 `veryfast`, at matched video payload size | [CPU, elapsed time, peak RSS, output size, PSNR and SSIM](results/2026-12-01-h264-matrix/README.md) |
| H.264 Fast/CABAC encode at measured PSNR points | FFmpeg 6.1.1 with libx264 Main/CABAC and default `veryfast` | [CPU, elapsed time, peak RSS, output size and PSNR](results/2026-12-01-cabac/README.md) |
| Complete ITU AVC Annex B vectors from Constrained Baseline through High 4:2:2 | FFmpeg 6.1.1 and packaged reconstructed YUV | [CPU, elapsed time, peak RSS and native frame checks](results/2026-12-06-avc-itu/README.md) |
| Monochrome H.264 on ITU AVC and ten-bit MP4 | FFmpeg 6.1.1 and packaged reconstructed YUV | [Native luma, frame timing, paired measurements and colour regression](results/2026-12-10-avc-monochrome/README.md) |
| Permitted AVC frame number gaps on all three ITU TANDBERG inputs | FFmpeg 6.1.1, packaged reconstructed YUV and earlier Mediana | [900 matching original pictures, AVI and MP4 timing, and paired measurements](results/2026-12-10-avc-frame-number-gaps/README.md) |
| AVC flexible macroblock ordering on the three original ITU streams | JM 19.1, packaged reconstructed YUV and earlier Mediana | [Seven map types, 717 matching pictures and paired measurements](results/2026-12-10-avc-fmo/README.md) |
| Extended-profile SP and SI decoding | JM 19.1, FFmpeg 6.1.1, archived YUV and earlier Mediana | [800 original pictures, independently encoded switching fixtures and paired measurements](results/2026-12-10-avc-switching/README.md) |
| H.264 auxiliary alpha in Annex B and MP4 | FFmpeg 6.1.1, archived planes and earlier Mediana | [Exact native YUVA, MP4 clocks, CPU and peak RSS](results/2026-12-10-avc-alpha/README.md) |
| ITU AVC Professional Profiles | FFmpeg 6.1.1 | [38-stream inventory and four paired High 10 / High 4:2:2 Intra measurements](results/2026-12-06-avc-itu-professional/README.md) |
| ITU AVC 14-bit 4:4:4 with jointly coded planes | FFmpeg 6.1.1 | [CAVLC Intra, High 4:4:4 Intra and Predictive decode](results/2026-12-06-avc-itu-444-14bit/README.md) |
| FATE 9-bit AVC 4:2:0, 4:2:2 and 4:4:4 | FFmpeg 6.1.1 | [Native samples, stream reinitialization and paired decode performance](results/2026-12-06-avc-fate-9bit/README.md) |
| H.264 MBAFF with constrained intra chroma DC | Mediana before and after the correction, plus FFmpeg 6.1.1 and ITU YUV | [Timing, native frame validation and AVC inventory recheck](results/2026-12-06-avc-mbaff-chroma-dc/README.md) |
