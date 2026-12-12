# FFV1 v3 in indexed Matroska

[Performance index](../../README.md) · [Matroska API](../../../matroska-ebml.md)

Mediana encodes independent progressive 8-bit planar YUV pictures with
FFV1 v3 default range coding and slice CRCs. The Matroska writer stores
native `V_FFV1` blocks with per-picture duration and seek cues.
[RFC 9043](https://www.rfc-editor.org/rfc/rfc9043.html) · [Matroska, RFC 9559](https://www.rfc-editor.org/rfc/rfc9559.html)

## Encoding

Three process runs per implementation and input share logical CPU 2 of an
Intel Core i5-12450H. Mediana uses Linux x64 Release Native AOT. FFmpeg 6.1.1
uses a single encoding thread, the default range table, context model 0,
four slices and a keyframe for every picture. Mediana uses one slice on
Foreman and four on the two 720p inputs. The measured operation reads the
same RAM-backed YUV4MPEG2 file and finalizes a RAM-backed Matroska file.
Reported values are medians with decimal MB for peak RSS.

| Source | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana initial CPU / elapsed / peak RSS | Mediana row traversal CPU / elapsed / peak RSS | Mediana CPU change |
| --- | ---: | ---: | ---: | ---: | ---: |
| Xiph Foreman, 352×288 at 30000/1001, 4:2:0 | 300 | 1.436 s / 1.437 s / 68.4 MB | 1.724 s / 1.724 s / 19.4 MB | 1.637 s / 1.642 s / 19.4 MB | −5.0% |
| Xiph Aerial, 1280×720 at 30, 4:2:0 | 180 | 8.151 s / 8.152 s / 207.3 MB | 10.516 s / 10.524 s / 19.4 MB | 9.947 s / 9.948 s / 19.4 MB | −5.4% |
| Xiph Ducks Take Off, 1280×720 at 50, 4:2:2 | 100 | 6.421 s / 6.422 s / 208.9 MB | 8.246 s / 8.248 s / 20.4 MB | 7.756 s / 7.756 s / 20.3 MB | −5.9% |

| Source | Matroska bytes, FFmpeg / Mediana | FFV1 payload bytes, FFmpeg / Mediana | Native samples |
| --- | ---: | ---: | --- |
| Foreman | 20,762,698 / 20,134,319 | 20,748,899 / 20,114,696 | Exact |
| Aerial | 123,584,817 / 123,927,183 | 123,576,197 / 123,915,257 | Exact |
| Ducks Take Off | 100,054,827 / 100,475,984 | 100,049,825 / 100,469,273 | Exact |

FFmpeg independently decoded both Mediana builds and its own output. All
580 pictures matched the source bytes at native sample precision, including
a seek into each file. No sample differences were found, so the lossless
PSNR is infinite. Both Mediana builds produced byte-identical Matroska
files across all repetitions. Every FFV1 picture had its expected PTS and
duration at the muxer's nanosecond precision. Mediana's maximum rounding
error for PTS or duration was one-third of a nanosecond. FFmpeg's container
used millisecond ticks.

[Process measurements](measurements.jsonl) · [Per-run validation](validation.jsonl) · [Encoded output details](encoding-output.jsonl) · [Builds, settings and input digests](metadata.json)

## Decoding

Three process pairs decode the same 123,927,183-byte Aerial Matroska file
written by Mediana. Both tools read the file to EOF and emit a native
YUV420 SHA-256 record per picture. All 180 hashes, presentation timestamps
and durations match exactly on the nanosecond clock. The input includes
four checksummed slices per picture.

| Decoder | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 9.498 s | 9.502 s | 62.3 MB |
| Mediana Native AOT | 13.519 s | 13.523 s | 28.8 MB |

[Process measurements](measurements.jsonl) · [Decode validation](decode-validation.json)

## Reproduction

Use the Xiph Derf archive's `foreman_cif.y4m`,
`Netflix_Aerial_4096x2160_60fps_10bit_420.y4m` and
`ducks_take_off_422_720p50.y4m`. Normalize Foreman and Ducks through FFmpeg
YUV4MPEG2 at their original geometry, timing and planar layout, and retain
the first 300 and 100 pictures respectively. For Aerial, retain 180 output
pictures with `crop=3840:2160,scale=1280:720:flags=area,fps=30,format=yuv420p`.
Match the input SHA-256 records before timing. [Xiph Derf archive](https://media.xiph.org/video/derf/)

Build the indicated revisions with `dotnet publish` on
`benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj`
in Release for `linux-x64`. Run these commands on the same CPU with RAM-backed
input and output, rotating their order for each repetition. Measure user
plus system CPU, monotonic elapsed time and peak RSS for the complete process.

```sh
taskset -c 2 Mediana.OperationComparison ffv1-encode INPUT.y4m OUTPUT.mkv FRAMES
taskset -c 2 ffmpeg -nostdin -v error -threads 1 -i INPUT.y4m -frames:v FRAMES \
  -threads:v 1 -c:v ffv1 -level 3 -coder range_def -context 0 -g 1 -slicecrc 1 \
  -slices 4 -fflags +bitexact REFERENCE.mkv
```

Use FFprobe to inspect packet counts, PTS, duration and keyframe flags. Decode
each file with FFmpeg `-xerror -pix_fmt PIXEL_FORMAT -c:v rawvideo -f hash
-hash sha256` and compare with the input decoded through the same native
pixel format. Seek using `-ss` before the input at 4.004 s, 3 s and 1 s for
Foreman, Aerial and Ducks, and compare the first decoded frame respectively.

For the decode comparison use the Mediana Aerial output. Run
`Mediana.OperationComparison video-corpus INPUT.mkv HASHES 0` and compare
with the FFmpeg `framehash` muxer using SHA-256, `-fps_mode passthrough`,
`-enc_time_base 1:1000000000`, raw video output, and one decoder and encoder
thread.

The measured writer supports one progressive, independently coded FFV1 v3
track. Higher precision, alpha, RGB, interlaced picture encoding and other
Matroska output track types remain open. The reader recognizes the native
`V_FFV1` mapping. The FFV1 `V_MS/VFW/FOURCC` files produced by FFmpeg 6.1.1
require a separate mapping.
