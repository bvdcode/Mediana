# Intra-frame video decoding performance

[Performance index](README.md) · [Measurement contract](methodology.md)

[Other video decoding](video.md) · [Video encoding and transcoding](video-encoding.md)

<!-- comparisons:start -->

| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="prores-decode-422"></a>`prores-decode-422` | decode: Whole ProRes 422 MOV to native frame hashes | Partial | ordinary | FFmpeg ProRes | — | — | — | — | — | [Related measurements](results/2026-12-06-video-corpus/README.md); target run open |
| <a id="dv-decode-dv25"></a>`dv-decode-dv25` | decode: Whole DV25 Type-2 AVI to native frame hashes | Partial | ordinary | FFmpeg DV | — | — | — | — | — | [Related measurements](results/2026-12-06-video-corpus/README.md); target run open |
| <a id="ffv1-decode-v3"></a>`ffv1-decode-v3` | decode: Whole FFV1 v3 AVI to native frame hashes | Partial | ordinary | FFmpeg FFV1 | — | — | — | — | — | [Related measurements](results/2026-12-06-video-corpus/README.md); target run open |
| <a id="mjpeg-decode-avi"></a>`mjpeg-decode-avi` | decode: Whole Motion JPEG AVI to native frame hashes | Partial | ordinary | FFmpeg MJPEG | — | — | — | — | — | [Related measurements](results/2026-12-06-video-corpus/README.md); target run open |

<!-- comparisons:end -->
