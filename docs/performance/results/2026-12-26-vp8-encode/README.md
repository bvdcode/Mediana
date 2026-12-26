# VP8 WebM encoding

This measurement adds a reproducible VP8 encoding row to the format matrix.
The source is the repository's 72-picture 128×80 I420 reconstruction fixture,
wrapped as YUV4MPEG2 at 24 fps. Mediana and FFmpeg 6.1.1/libvpx use one
encoding thread, quantizer 32 and a 30-picture key-frame interval.

| Engine | CPU | Elapsed | Peak RSS | WebM bytes | Source PSNR |
| --- | ---: | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1/libvpx | 134.8 ms | 136.8 ms | 50.1 MiB | 70,031 | 40.01 dB |
| Mediana | 158.4 ms | 164.2 ms | 38.1 MiB | 120,123 | 37.11 dB |

Mediana used 24.0% less peak RSS, while CPU time was 17.5% higher and elapsed
time was 20.0% higher. Its output is 71.5% larger on this small alternate-
reference fixture and has 2.90 dB lower full-frame YUV PSNR. This is a real
encoding result, but it does not establish parity with libvpx. The existing
in-memory VP8 report remains the broader quality-matched comparison.

Both outputs decode to 72 complete 128×80 I420 pictures with FFmpeg. The source
fixture hash is recorded in `metadata.json`; per-process measurements and the
output fingerprints are in `measurements.jsonl`. The source PSNR calculation
covers all Y, U and V samples in display order.

## Reproduction

The input is `tests/Mediana.Tests/Data/Vp8/altref.yuv`, 1,105,920 bytes, with
`YUV4MPEG2 W128 H80 F24:1 Ip A1:1 C420jpeg` and 72 `FRAME` records. Build the
comparison consumer, then run:

```sh
Mediana.OperationComparison vp8-encode input.y4m mediana.webm 72 32 30
ffmpeg -f yuv4mpegpipe -i input.y4m -c:v libvpx -threads 1 \
  -qmin 0 -qmax 63 -crf 32 -g 30 -an reference.webm
```

The measured runs used fresh processes and three repetitions per engine. FFmpeg
output metadata is not byte-stable between processes, so validation uses decoded
frames, dimensions and source error rather than a container hash.
