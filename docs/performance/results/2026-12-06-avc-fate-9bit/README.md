# H.264 9-bit decoding on FATE

[H.264 Annex B comparisons](../../video-avc-annexb.md)

Mediana `d57e3118` returns native 9-bit samples in the low bits of 16-bit
words. The checked inputs come from the FATE [H.264 reinitialization tests](https://github.com/FFmpeg/FFmpeg/blob/master/tests/fate/h264.mak)
and the [H.264 4:4:4 sample directory](https://fate-suite.ffmpeg.org/h264-444/).

## Output verification

The complete FATE `444_9bit_cavlc.h264` file matches all ten native picture
hashes from FFmpeg 6.1.1. Mediana and FFmpeg both report unavailable intra
prediction neighbours in `444_9bit_cabac.h264`. FFmpeg 6.1.1 with `-xerror`
writes zero pictures from that file, so it has no complete reference output.
The two 9-bit subsampled sequences below both use CABAC.

The original reinitialization streams are decoded directly by Mediana. For
FFmpeg, each original is split at the first SPS of the second sequence to
preserve native sampling and precision. Hashes from the independently decoded
sections are joined in order. All 200 pictures match Mediana's output on the
original, unsplit files.

| Original input | Split offset in bytes | First 50 pictures | Last 50 pictures |
| --- | ---: | --- | --- |
| `h264/reinit-small_420_9-to-small_420_8.h264` | 75,011 | 9-bit 4:2:0 | 8-bit 4:2:0 |
| `h264/reinit-small_422_9-to-small_420_9.h264` | 80,964 | 9-bit 4:2:2 | 9-bit 4:2:0 |

[Reinitialization hashes](reinitialization.jsonl)

## Paired performance

Five alternating fresh-process pairs use logical CPUs 2 and 4 of an Intel
Core i5-12450H. Mediana uses .NET 11 Native AOT. FFmpeg uses one decoder thread
and one output thread. Each invocation opens, decodes and hashes the entire
selected sequence. The 4:2:0 and 4:2:2 cases use the first sections described
above. The native frame hashes match in every pair. Annex B carries no
container timestamps.

| Input | Input bytes | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| 4:4:4, CAVLC, 960×540 | 349,178 | 10 | 269 ms / 225 ms / 86.6 MB | 285 ms / 281 ms / 54.8 MB |
| 4:2:0, CABAC, 240×196 | 75,011 | 50 | 77 ms / 78 ms / 60.8 MB | 87 ms / 86 ms / 21.1 MB |
| 4:2:2, CABAC, 240×196 | 80,964 | 50 | 89 ms / 86 ms / 61.4 MB | 100 ms / 100 ms / 21.6 MB |

[Process measurements](measurements.jsonl) · [Observed ranges](ranges.csv) ·
[Frame validation](validation.jsonl) · [Input hashes and exact commands](metadata.json)
