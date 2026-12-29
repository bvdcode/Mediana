# Long MPEG-4 Visual AVI decoding

This report measures the complete 60-second MPEG-4 Visual AVI input with 1,440 1280×720 frames at 24 fps. Mediana and FFmpeg 6.1.1 decoded the complete first video track in five fresh processes pinned to logical CPUs 2 and 4.

The input file is identified by SHA-256 in [metadata.json](metadata.json). The reference used raw `yuv420p` output and one video worker thread.

| Codec | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | CPU Δ | Elapsed Δ | Peak RSS Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| MPEG-4 Visual | 6.154 s / 5.012 s / 72.0 MiB | 4.458 s / 4.033 s / 68.7 MiB | −27.6% | −19.5% | −7.1% |

All five processes decoded 1,440 frames successfully. Every frame hash differs from FFmpeg. A full raw YUV comparison for repetition 1 measured 7,907,629 different bytes out of 1,990,656,000. The mean per-frame PSNR between the two decoded outputs was 72.34 dB, the global PSNR was 72.08 dB, and the minimum per-frame PSNR was 69.78 dB. These values identify a reproducible reconstruction difference that remains separate from the performance result. The raw quality measurements are in [quality.json](quality.json), with process records in [measurements.jsonl](measurements.jsonl) and frame comparisons in [validation.jsonl](validation.jsonl).

Mediana is faster and uses less peak memory on this input, but this workload remains non-pixel-equivalent to FFmpeg and needs codec investigation before it can be treated as a bit-exact replacement.

## Reproduction

Build the Release comparison consumer and run `video-corpus` against the AVI input. Use the FFmpeg command recorded in [metadata.json](metadata.json), pin both processes to two logical CPUs, and repeat the case five times. Compare framehash rows and the raw YUV output with the PSNR filter.
