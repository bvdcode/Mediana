# MPEG-2 field-picture decode

The [H.262 decoder](https://www.itu.int/rec/T-REC-H.262/en) assembles
complementary top and bottom pictures in a shared interleaved surface.
A P-coded second field can predict from the first field. The decoder
carries field order and repeated-field cadence on the output frame
and derives exact durations from the sequence clock.

The complete, unmodified elementary inputs are
[FATE HHI](https://fate-suite.ffmpeg.org/mpeg2/hhi_burst_422_short.bits)
and [FATE Sony CT3](https://fate-suite.ffmpeg.org/mpeg2/sony-ct3.bs).
HHI uses 720 × 608 4:2:2 with a separately coded B-picture field pair.
Sony CT3 uses 720 × 480 4:2:0 with separately coded I/P and B/B pairs,
both field orders and repeated-field cadence.

## Complete decode against FFmpeg

Mediana `08555dc1` uses .NET 11 Native AOT on Linux x64. Each row has five
alternating fresh process pairs on CPUs 2 and 4 of an Intel Core i5-12450H.
FFmpeg 6.1.1 uses two decoder threads and one output thread. Input and
output are RAM-backed. Both engines decode to EOF and write native YUV
frame hashes. FFmpeg uses the sequence clock of 25 or 30 Hz and shifts
its presentation timeline to zero. Each cell reports median CPU time,
elapsed time and decimal peak RSS.

| Input | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS |
| --- | ---: | ---: |
| FATE HHI | 62.6 ms / 59.4 ms / 61.3 MB | 57.1 ms / 56.8 ms / 23.5 MB |
| FATE Sony CT3 | 47.1 ms / 47.3 ms / 57.0 MB | 21.7 ms / 21.9 ms / 19.7 MB |

Every frame size, presentation timestamp and duration matches. On Sony CT3,
three pictures last 1/20 second and the other four last 1/30 second.
A separate output run compares every raw sample across the native planes.

| Input | Frames | Native bytes per engine | Max error Y / Cb / Cr | PSNR (dB) |
| --- | ---: | ---: | ---: | ---: |
| FATE HHI | 4 | 3,502,080 | 2 / 2 / 2 | 66.28 |
| FATE Sony CT3 | 7 | 3,628,800 | 2 / 2 / 2 | 69.37 |

Use `video-corpus-yuv input output.yuv 0` to obtain Mediana's native planes.
FFmpeg uses `-map 0:0 -pix_fmt yuv422p -fps_mode passthrough -f rawvideo`
for HHI and `yuv420p` for Sony CT3.
[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Native sample errors and digests](sample-quality.jsonl) · [Input hashes and commands](metadata.json)

## Existing frame-picture paths

Five direct comparisons with `b7c878a5` use the same CPU and process
settings. All 360 progressive Aerial and four interlaced Tcela frame hashes,
timestamps and durations match in every pair.

| Input | Before CPU / elapsed / RSS | After CPU / elapsed / RSS |
| --- | ---: | ---: |
| Xiph Aerial 720p30 | 1,742 ms / 1,721 ms / 29.5 MB | 1,740 ms / 1,724 ms / 29.8 MB |
| FATE Tcela | 27.9 ms / 27.9 ms / 20.4 MB | 28.6 ms / 28.1 ms / 20.3 MB |

[Process measurements](regression-measurements.jsonl) ·
[Frame verification](regression-validation.jsonl) ·
[Input hashes and commands](regression-metadata.json)

## Open cases

FATE `t.mpg` sets `frame_pred_frame_dct` on all 706 field pictures.
H.262 §6.3.10 requires that flag to be zero for field pictures, and
the decoder rejects the inconsistent flags. The FATE copy of
`mpeg2_field_encoding.ts` ends with 60 bytes of a 188-byte transport packet.
Low-delay field pairs with variable display periods and MPEG-2 encoding remain open.
