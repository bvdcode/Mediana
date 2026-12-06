# Complete H.264 transcode with local CAVLC and B motion pricing

Both engines decode the same 30-minute 720p24 MP4 and write all 43,201
video pictures to MPEG-TS on the same two P cores. Mediana uses local
CAVLC reconstruction, packed CABAC decisions, Fast CABAC QP25, temporal
quantization and adaptive B-picture transforms with a B QP offset of +5.
FFmpeg uses two libx264 `veryfast` threads at CRF18.58. Both write to
memory-backed storage, and the table reports the median of three runs.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM | Estimated other CPU (s) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana | 378.26 | 689.35 | 162.25 | 862,536,856 | 45.302062 | 0.988237 | 6.69 |
| FFmpeg / libx264 | 363.95 | 604.34 | 172.61 | 656,588,308 | 45.270483 | 0.990636 | 34.01 |

Both engines reproduce every output fingerprint across all rotations.
Independent FFmpeg decoding checks 43,201 pictures and increasing DTS.
Maximum deviation from the normalized source PTS is 1/180,000 s for
Mediana and 1/800 s for libx264.

Mediana uses 1.04× elapsed and 1.14× CPU time. Its transport is 31.4% larger at +0.032 dB PSNR and -0.002399 SSIM.

The initial Mediana B-picture run on the same source and cores took
411.87 s elapsed and 770.17 CPU s, used 170.75 MiB peak RSS and produced
906,216,212 bytes. It used QP25 with a B offset of +4. The current median
reduces elapsed by 8.2%, CPU by 10.5%, peak RSS by 5.0% and size by 4.8%.
The PSNR difference is +0.007 dB and the SSIM difference is +0.000318.
[Initial B-picture measurement](../2026-12-01-sustained-avc/b-pictures.md#current-build-on-the-same-cores)

[Configuration](metadata.json) · [Timing samples](measurements.jsonl) · [Decoded output](validation.jsonl) · [Cold HLS comparisons](../2026-12-03-hls-combined/README.md)
