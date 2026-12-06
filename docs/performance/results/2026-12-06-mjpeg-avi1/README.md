# OpenDML AVI1 Motion JPEG field pairs

[FATE's original AVI](https://fate-suite.ffmpeg.org/mjpeg/mjpeg_field_order.avi)
is 725,126 bytes. Each coded picture stores two 468 × 156 baseline JPEG fields
with separate quantization tables, DRI segments and no Huffman table
segments. The APP0 extents include two `FF` padding bytes after each field.
[OpenDML, section 7](https://www.jmcgowan.com/odmlff2.pdf#page=37)

## Full file decode

.NET 11 Linux x64 Native AOT Mediana `f285d3a6` and FFmpeg 6.1.1 ran five
alternating fresh-process pairs on logical CPUs 2 and 4 of an Intel Core i5-12450H.
Input and output were RAM-backed. Each command opened the file, decoded all
three pictures to 468 × 312 RGBA and wrote frame hashes. FFmpeg used two
decoder threads, one filter thread, centered bilinear 4:2:2 reconstruction
and a full-range BT.601 matrix.

| Decoder | CPU median | Elapsed median | Peak RSS median |
| --- | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 46.90 ms | 47.16 ms | 58.01 MB |
| Mediana | 37.85 ms | 39.91 ms | 19.79 MB |

CPU ranges were 46.54–48.02 ms for FFmpeg and 37.23–45.24 ms for Mediana.
This three-picture workload includes substantial process startup time.
Mediana `1d93ff4c` rejects the first scan because the Huffman tables are absent.

Complete RGBA checks covered 1,314,144 RGB samples at **65.06 dB PSNR**
with a maximum difference of three codes. All alpha samples equal 255.
Decoding the two JPEG fields individually in FFmpeg confirms that the first
stored field supplies odd rows and the second supplies even rows in the
[FATE reference](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/tests/ref/fate/mjpeg-ticket3229).

Both decoders return PTS 0, 6 and 8 at 1/30 s. Mediana reports presentation
durations of 6, 2 and 1 ticks, holding decoded pictures across the six empty
AVI video chunks. FFmpeg reports a coded duration of one tick for each returned
picture. The framehash comparison counts the first two duration differences.

A separate public API check on .NET 11 reports interlaced 468 × 312 4:2:2
geometry and seeks forward and backward after draining the file. Targets 8,
2, 7, 0 and 6 select pictures 8, 0, 6, 0 and 6, with the same RGBA hashes
as sequential decoding. The session releases all owned media buffers.

[Process measurements](measurements.jsonl) · [Frame comparison](validation.jsonl) ·
[Input and command metadata](metadata.json) · [Per-field RGB errors and clocks](sample-quality.json)

## Progressive regression comparison

Three fresh-process pairs per input compare `1d93ff4c` with `f285d3a6` on
the same hardware and affinity. All 240 RGBA frames, timestamps and durations
match across both builds.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| Xiph Aerial 720p30 4:2:0 | 3,546.8 ms / 3,536.3 ms / 37.0 MB | 3,524.7 ms / 3,513.4 ms / 37.0 MB |
| Xiph Dancers 540p24 4:2:2 | 237.5 ms / 234.5 ms / 29.6 MB | 233.9 ms / 232.1 ms / 26.5 MB |
| Matroska 4:4:4 test input | 10.5 ms / 10.0 ms / 18.6 MB | 10.7 ms / 10.1 ms / 18.6 MB |

[Process measurements](regression-measurements.jsonl) · [Frame comparison](regression-validation.jsonl) ·
[Input and command metadata](regression-metadata.json)
