# Xvid reference edges on Color16

[Color16](https://samples.ffmpeg.org/V-codecs/MPEG4/color16.avi) is a 117-picture
712 × 368 Xvid AVI. The AVI FourCC and early unversioned object-layer header
identify a stream that extends its references from the visible picture edge.
Mediana applies the historical rule by filling the unused portion of each
reference plane in place. [Xvid edge rules](https://github.com/arthenica/xvidcore/blob/master/xvidcore/src/image/image.c#L130-L159)

FFmpeg 6.1.1 gives identical hashes and timings with `-bug autodetect` and
`-bug no_padding+qpel_chroma+dc_clip+edge`. Removing only `edge` from the
explicit flags first changes decoded samples at picture 4 (zero-based). Before
the fix, Mediana reaches 56.54 dB against FFmpeg with that edge rule disabled
and 40.62 dB against its default output. The fix reaches 56.53 dB against
default FFmpeg, with maximum luma/Cb/Cr differences reduced from 165/129/133
to 8/5/4. All timestamps and durations match and each decoder produces
45,983,808 visible YUV samples. [Earlier sample comparison](../2026-12-06-avi-vop-clock/sample-quality.jsonl)

## Complete decode versus FFmpeg

Five alternating fresh-process pairs include AVI indexing, complete decode
and hashing every visible sample. Mediana `99ddabd6` uses .NET 11 Linux x64
Native AOT. FFmpeg 6.1.1 uses two decoder threads and one output thread.
Both run on logical CPUs 2 and 4 of an Intel Core i5-12450H with RAM-backed
inputs and outputs. The raw sample comparison runs separately from timing.

| Decoder | CPU median | Elapsed median | Peak RSS median |
| --- | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 212.9 ms | 161.0 ms | 59.6 MB |
| Mediana | 202.3 ms | 194.8 ms | 21.5 MB |

[Process measurements](measurements.jsonl) · [Timing and frame validation](validation.jsonl) ·
[Inputs and commands](metadata.json) · [Full sample comparison](sample-quality.jsonl)

## Existing AVI videos before and after the change

Five alternating pairs compare `a5b7fb3e` and `99ddabd6` with the same CPU
affinity and storage. All 871 frame hashes, timestamps and durations match
between the two builds.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| Xvid with MP3, 591 pictures | 397.9 ms / 368.6 ms / 22.7 MB | 398.5 ms / 369.8 ms / 22.8 MB |
| DivX 6.0 quarter-pixel motion, 280 pictures | 289.6 ms / 274.8 ms / 22.5 MB | 290.2 ms / 275.1 ms / 22.5 MB |

[Regression measurements](regression-measurements.jsonl) ·
[Exact frame validation](regression-validation.jsonl) · [Inputs and commands](regression-metadata.json)
