# HEVC High Throughput decoding

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Earlier Range Extensions coverage](../2026-12-10-hevc-monochrome/README.md)

Mediana `987236ae` reads High Throughput profile 5 with eight-, ten- or
twelve-bit samples. When signalled, the CABAC interval changes to 256
before the first bypass-coded sign or remainder in a residual coefficient
group with escape data. The alignment leaves the input position and offset
unchanged. [ITU-T H.265 §7.3.8.11, §9.3.4.3.6 and Annex A.3.6](https://www.itu.int/rec/T-REC-H.265)

## Independent reconstruction checks

HM 18.0 matches the published native YUV digest on all twelve profile-5
files in the [ITU Range Extensions corpus](https://www.itu.int/wftp3/av-arch/jctvc-site/bitstream_exchange/draft_conformance/RExt/).
Mediana matches on all nine files with eight-, ten- or twelve-bit samples.
These include CABAC alignment, extended transform precision, WPP, tiles,
and joint WPP and tile coding. The two Apple archives for ordinary eight-bit
WPP and tile coding contain the same bitstream. Three inputs use sixteen-bit
samples and still stop at Mediana SPS validation.

FFmpeg 6.1.1 matches the ITU digest on one profile-5 file and differs on
eight. On the remaining three it stops on sixteen-bit input.
[Per-file ITU, HM, Mediana and FFmpeg digests](high-throughput-digests.jsonl)

For the Apple 1080p 4:2:2 10-bit stream, an MP4 stream copy also decodes to
the published ITU digest. Mediana probe reports High Throughput, the visible
dimensions, and the 4:2:2 sample layout. [MP4 verification](mp4-validation.json)

## Paired complete decode

Three alternating fresh-process pairs use .NET 11 Linux x64 Native AOT on
logical CPUs 2 and 4 of an Intel Core i5-12450H. The reference is HM 18.0
Release with high bit depth enabled, except for the Apple WPP-only pair
which uses FFmpeg 6.1.1 with two decoder threads and one output thread.
Both decoders write native samples in display order. The complete output
is checked byte for byte outside timing. Raw Annex B has no container timing.

The sustained case uses the first 150 pictures of
[Xiph Foreman CIF](https://media.xiph.org/video/derf/y4m/foreman_cif.y4m),
SHA-256 `b0e3c35eff9fe1da91521a02eb9f0e3ef4bc5aec341ecef1567cd87f1711267b`.
FFmpeg 6.1.1 converts them to ten-bit planar 4:4:4. HM encodes that raw
picture sequence at a nominal 25 fps with aligned CABAC bypass and extended
transform precision. The comparison measures complete decode to native YUV.

```sh
ffmpeg -nostdin -v error -xerror -filter_threads 1 -threads 1 \
  -i foreman_cif.y4m -frames:v 150 -pix_fmt yuv444p10le \
  -c:v rawvideo -threads 1 -f rawvideo foreman444p10.yuv
TAppEncoder -c cfg/encoder_intra_high_throughput_rext.cfg \
  -i foreman444p10.yuv -b foreman-high-throughput-444p10.hevc \
  -o foreman-recon.yuv -wdt 352 -hgt 288 -fr 25 -f 150 -q 32 \
  --InputChromaFormat=444 --ChromaFormatIDC=444 \
  --InputBitDepth=10 --InternalBitDepth=10 --OutputBitDepth=10 \
  --MaxBitDepthConstraint=16 --AlignCABACBeforeBypass=1 --ExtendedPrecision=1
```

| Input | Encoded bytes | Pictures | Reference | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | --- | ---: | ---: |
| Apple 8-bit WPP | 49,108 | 3 | FFmpeg 6.1.1 | 0.068 s / 0.067 s / 76.8 MB | 0.058 s / 0.057 s / 21.4 MB |
| Apple 1080p 4:2:2 10-bit WPP and tiles | 49,877 | 3 | HM 18.0 | 0.233 s / 0.233 s / 216.6 MB | 0.131 s / 0.131 s / 45.0 MB |
| Apple 4:2:0 8-bit WPP and tiles with bypass alignment | 49,846 | 3 | HM 18.0 | 0.096 s / 0.097 s / 79.6 MB | 0.057 s / 0.056 s / 21.2 MB |
| Sony 4:4:4 8-bit intra | 187,218 | 2 | HM 18.0 | 0.069 s / 0.071 s / 20.9 MB | 0.062 s / 0.062 s / 15.5 MB |
| Sony 4:4:4 10-bit intra | 298,803 | 2 | HM 18.0 | 0.075 s / 0.076 s / 20.6 MB | 0.071 s / 0.071 s / 16.3 MB |
| Sony 4:4:4 12-bit intra | 413,760 | 2 | HM 18.0 | 0.080 s / 0.080 s / 20.4 MB | 0.082 s / 0.082 s / 16.8 MB |
| Xiph Foreman 4:4:4 10-bit intra | 627,830 | 150 | HM 18.0 | 0.810 s / 0.810 s / 26.1 MB | 1.081 s / 1.074 s / 17.8 MB |

All 165 pictures match in every paired run. The Foreman reconstruction
also matches the HM encoder output. Mediana uses 1.33× HM elapsed time
and 68% of its peak RSS. The two- and three-picture cases include
process startup.

[HM build and hashes](hm-reference.json) · [Input hashes and commands](metadata.json) ·
[Measurements](measurements.jsonl) · [Native output validation](validation.jsonl) ·
[Earlier unsupported-profile diagnostics](baseline-diagnostics.jsonl)

## Corpus coverage

Across the 49 ITU Range Extensions files, 31 now match FFmpeg in 930
pictures. Ten additional files match their published ITU digests and HM
but differ from FFmpeg 6.1.1. Both Mediana and FFmpeg stop on eight files.
[Per-file ITU results](itu-coverage.jsonl) ·
[Rechecked extended precision controls](extended-intra-controls.jsonl)

In FATE, the Apple WPP-only file adds three matching pictures. The total is
164 of 188 files and 8,783 pictures matching FFmpeg. The other 187 files
retain their prior outcomes. [Per-file FATE results](fate-coverage.jsonl)

[Subsequent fourteen- and sixteen-bit decoding](../2026-12-10-hevc-wide/README.md)

## Before and after on previously supported inputs

Both Mediana revisions produce identical native frame hashes. The elapsed
medians differ by 1.9% on the Main 4:2:0 case and 0.4% on Main 4:2:2 10.

| Input | Mediana before CPU / elapsed / peak RSS | Mediana after CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| `DSLICE_B_HHI_5.bit` | 1.223 s / 1.221 s / 49.4 MB | 1.244 s / 1.244 s / 49.2 MB |
| `Main_422_10_A_RExt_Sony_1.bin` | 2.392 s / 2.388 s / 91.9 MB | 2.401 s / 2.397 s / 92.1 MB |

[Before measurements](regression-before-measurements.jsonl) · [After measurements](regression-after-measurements.jsonl) ·
[Before checks](regression-before-validation.jsonl) · [After checks](regression-after-validation.jsonl) ·
[Before commands](regression-before-metadata.json) · [After commands](regression-after-metadata.json)
