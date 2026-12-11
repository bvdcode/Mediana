# H.264 auxiliary alpha decoding

[Annex B comparisons](../../video-avc-annexb.md) · [AVC reports](../../reports-avc.md) ·
[AVCv1 and FRExt inventory](../2026-12-06-avc-itu/README.md)

Mediana reads the sequence parameter extension and reconstructs the associated
monochrome auxiliary picture with independent prediction and marking state.
The color picture and an already normalized alpha picture share one immutable
pixel allocation. A different alpha range uses a lookup table for display and
retains the original monochrome samples for prediction. The output describes
straight alpha at its signaled precision.
[ITU-T H.264 sections 7.4.1.2.3 and 7.4.2.1.2](https://www.itu.int/rec/T-REC-H.264-202606-I/en)

## Original ITU input

`alphaconformanceG.264` contains forty 960×544 color and alpha pairs. Its
color NALs are byte-identical to the corresponding slices of the archive's
color stream. The auxiliary slice payloads match the archive's independently
decodable monochrome stream. The archives' reconstructed Y, Cb, Cr and alpha
samples agree byte for byte with the Mediana result. FFmpeg independently
decodes the two components and combines their native samples to the same
52,224,000-byte output.

The derived MP4 preserves the source pictures and assigns timestamps at
25 frames per second. Both decoders produce the same PTS and durations for
all forty pictures. A PNG preview of the first MP4 frame preserves the
archive's entire first alpha plane.
[Mediana frame hashes and clocks](mediana-mp4.framehash) ·
[FFmpeg frame hashes and clocks](reference-mp4.framehash)

## Paired native measurements

Nine alternating fresh-process pairs run on logical CPU 2 of an Intel Core
i5-12450H. Mediana uses Linux x64 .NET 11 Native AOT. FFmpeg 6.1.1 uses one
thread per decoder, one filter thread and one rawvideo output thread.
Both commands read and write the complete forty-picture output. The Annex B
reference reads the two original component streams cut to the same forty
pictures. The MP4 reference reads the same MP4 for color and the paired
elementary stream for alpha. Values are medians.

| Input | Mediana input bytes | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: |
| ITU Annex B | 3,459,347 | 219.0 ms / 220.2 ms / 74.0 MB | 312.4 ms / 312.9 ms / 42.3 MB |
| ITU MP4 | 3,460,378 | 207.2 ms / 208.1 ms / 73.9 MB | 313.8 ms / 314.3 ms / 41.9 MB |

The standalone color and monochrome controls compare Mediana builds before
and after auxiliary support. Each writes identical native frame hashes.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| Color | 237.4 ms / 237.9 ms / 37.7 MB | 235.5 ms / 236.0 ms / 37.7 MB |
| Monochrome | 98.1 ms / 98.6 ms / 31.6 MB | 98.8 ms / 99.2 ms / 31.7 MB |

The same Native AOT build reproduces the verified output of the 200 previously
supported streams. This completes the 201-input AVCv1/FRExt inventory. Tests
also cover eight- and ten-bit alpha, inverted range normalization, reference
retention across pictures, and restart checks for the out-of-band
configuration. Premultiplied auxiliary video remains an open decoding case.

[Input manifest](inputs.jsonl) · [Measurements](measurements.jsonl) ·
[Output verification](validation.jsonl) · [Per-file regression](regression.jsonl) ·
[Additional regression](additional-regression.jsonl) · [Build and run settings](metadata.json)

## Reproduction

Extract the original members from the
[ITU FRExt archive](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/FRExt/).
Cut the companion elementary streams at the first VCL start code after
picture forty. The archive supplies the patched monochrome sequence header.

```sh
python3 - <<'PY'
from pathlib import Path
import re

for member, output in [('test8b43.264', 'color.264'), ('test7a43.264patched', 'alpha.264')]:
    data = Path(member).read_bytes()
    marks = re.finditer(rb'\x00\x00(?:\x00)?\x01', data)
    pictures = [m.start() for m in marks if data[m.end()] & 31 in (1, 5)]
    Path(output).write_bytes(data[:pictures[40]])
PY

ffmpeg -nostdin -v error -xerror -i alphaconformanceG.264 -map 0:v -c copy \
  -bsf:v 'setts=pts=N:dts=N:duration=1:time_base=1/25' -movflags +faststart alphaconformanceG.mp4

taskset -c "$cpu" Mediana.OperationComparison video-corpus-yuv alphaconformanceG.264 mediana.yuva 0
taskset -c "$cpu" ffmpeg -nostdin -v error -xerror -threads 1 -i color.264 \
  -threads 1 -i alpha.264 -filter_complex_threads 1 \
  -filter_complex '[1:v]extractplanes=y[alpha];[0:v][alpha]alphamerge' \
  -an -threads 1 -c:v rawvideo -pix_fmt yuva420p -fps_mode passthrough -f rawvideo reference.yuva
cmp mediana.yuva reference.yuva
```
