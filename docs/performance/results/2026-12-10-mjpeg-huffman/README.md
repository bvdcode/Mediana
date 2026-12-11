# Motion JPEG AVI with per-picture Huffman tables

[Video reports](../../reports-video.md) ·
[Source preparation and standard-table results](../2026-12-10-mjpeg-encode/README.md)

`JpegEncodingOptions.OptimizeHuffmanTables` builds canonical Huffman tables
from the entropy symbol frequencies of each picture. The encoder transforms
each block once, retains the resulting entropy values in allocator-budgeted
storage and reuses the capacity for later pictures. JPEG marker padding remains
reserved as described in [ITU-T T.81 Annex K.2](https://www.w3.org/Graphics/JPEG/itu-t81.pdf).

## Full-sequence comparisons

Three fresh processes per encoder and mode rotate order on logical CPU 6
of an Intel Core i5-12450H. Both Mediana modes use the same .NET 11 Linux
x64 Native AOT executable at `91b8224e`. FFmpeg 6.1.1 uses one MJPEG thread
and `-huffman optimal`. Timing includes reading the raw input and writing
and completing indexed AVI. Entries are medians in CPU seconds / elapsed
seconds / peak RSS in decimal MB.

| Input | Frames | Mediana standard | Mediana optimized | FFmpeg/libavcodec | Mediana CPU change |
| --- | ---: | ---: | ---: | ---: | ---: |
| Xiph Aerial, 720p30 4:2:0 | 180 | 2.116 / 2.119 / 18.0 | 2.272 / 2.273 / 21.5 | 1.185 / 1.191 / 67.7 | +7.4% |
| Xiph Dancers, 540p24 4:2:2 | 48 | 0.269 / 0.270 / 14.3 | 0.273 / 0.277 / 14.7 | 0.102 / 0.103 / 61.0 | +1.4% |

The Mediana quantization quality remains 80 for Aerial and 81 for Dancers.
FFmpeg uses quantizers 5 and 3 respectively. PSNR and SSIM compare all
decoded JPEG components to the original samples. Quality pairs below are
Mediana optimized / FFmpeg.

| Input | Mediana standard AVI bytes | Mediana optimized AVI bytes | FFmpeg AVI bytes | Mediana size change | PSNR dB | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Xiph Aerial, 720p30 4:2:0 | 36,694,690 | 36,332,874 | 28,262,920 | -1.0% | 36.511 / 36.495 | 0.950618 / 0.946590 |
| Xiph Dancers, 540p24 4:2:2 | 1,251,908 | 1,048,600 | 818,278 | -16.2% | 46.270 / 46.260 | 0.974781 / 0.975152 |

## Complete output verification

FFmpeg independently decodes both Mediana AVIs to native 4:2:0 or 4:2:2
frame hashes. All 228 pictures, sample formats and frame clocks match
between the two entropy modes. The standard files reproduce the SHA-256
values in the earlier report. FFprobe verifies the complete packet clock
and picture count in all outputs. Each subsequent run produces the
same encoded bytes for its mode and input.

[Reference pairs](measurements.jsonl) · [Mediana before and after](before-after-measurements.jsonl) ·
[Decoded samples, quality and clocks](validation.jsonl) · [Commands and fingerprints](metadata.json)

## Reproduction

Prepare the same 180 Aerial and 48 Dancers pictures using the
[source instructions](../2026-12-10-mjpeg-encode/README.md#reproduction).
Build `Mediana.OperationComparison` in Release for `linux-x64` with Native AOT.
Use `mjpeg-encode INPUT OUTPUT WIDTH HEIGHT FPS QUALITY 420|422` and
append `--optimize-huffman` to enable the per-picture tables. Run the
[recorded commands](metadata.json) in the recorded order. Verify complete
native frames with FFmpeg `framehash` and exact AVI packet clocks with FFprobe.
