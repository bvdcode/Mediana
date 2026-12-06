# AVI MPEG-4 Visual with constant coded picture times

[Numbers Xvid](https://samples.ffmpeg.org/ffmpeg-bugs/numbers-bug/numbers.avi)
and [Color16 Xvid](https://samples.ffmpeg.org/V-codecs/MPEG4/color16.avi)
carry I/P VOPs that all report the same coded time. The AVI track headers
declare distinct timestamps. Compatible AVI reads use those timestamps when
the coded track contains only I/P pictures and has a constant VOP clock.
Both files decode completely with matching presentation times and durations
against FFmpeg. Strict AVI reads reject the conflicting clocks.

## Numbers decode

Five alternating fresh-process pairs decode all 10 pictures and hash every
visible YUV sample. Mediana `a5b7fb3e` uses .NET 11 Linux x64 Native AOT.
FFmpeg 6.1.1 uses two decoder threads and one output thread. The processes
run on logical CPUs 2 and 4 of an Intel Core i5-12450H with RAM-backed inputs
and outputs.

| Decoder | CPU median | Elapsed median | Peak RSS median |
| --- | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 37.1 ms | 37.0 ms | 57.3 MB |
| Mediana | 12.4 ms | 12.5 ms | 18.9 MB |

All 983,040 YUV samples were compared outside timing. Aggregate PSNR is
64.65 dB and maximum luma/Cb/Cr differences are 5/4/4. The 10-frame run
includes process startup and AVI indexing.

[Process measurements](measurements.jsonl) · [Frame validation](validation.jsonl) ·
[Inputs and commands](metadata.json) · [Sample comparison](sample-quality.jsonl)

## Color16 reconstruction

All 117 timestamps and durations match. The sample comparison gives 40.62 dB
PSNR with maximum luma/Cb/Cr differences of 165/129/133. The earliest large
luma difference appears on the right edge and propagates through later
predicted pictures. Color16 has no matched-output timing result in this series.
The [reference-edge series](../2026-12-06-xvid-reference-edges/README.md)
verifies matched reconstruction and complete decode timings after the fix.

## Existing AVI videos before and after the change

Five alternating pairs compare `ae072c58` and `a5b7fb3e` with the same CPU
affinity and storage. All 871 decoded YUV frame hashes, presentation times
and durations match between the two builds.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| Xvid with MP3, 591 pictures | 397.0 ms / 383.9 ms / 22.8 MB | 391.2 ms / 371.1 ms / 22.7 MB |
| DivX 6.0 quarter-pixel motion, 280 pictures | 289.5 ms / 275.5 ms / 22.7 MB | 286.7 ms / 274.2 ms / 22.7 MB |

[Regression measurements](regression-measurements.jsonl) ·
[Exact frame validation](regression-validation.jsonl) · [Inputs and commands](regression-metadata.json)
