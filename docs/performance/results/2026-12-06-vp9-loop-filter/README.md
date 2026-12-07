# VP9 deblocking on Foreman and Bosphorus

The [input preparation and checksums](../2026-12-06-vp9-sustained/README.md)
cover four complete WebM streams. They include 8-bit 4:4:4, 10-bit 4:2:0
and 12-bit 4:4:4 at resolutions from 352 × 288 to 1920 × 1080.

## Changes

Each filter pass clips its edge grid to the coded picture before visiting its
samples. Adjacent four-sample groups on the same edge share block metadata and
filter thresholds. Thresholds depend on the frame's depth and sharpness and
are computed once for each filter level. The implementation keeps the same
superblock and edge order and preserves the narrow filter on subsampled
picture boundaries.

The eight-sample flat filter uses the samples already examined for flatness.
The sixteen-sample filter reuses samples checked for extended flatness and
updates a sliding sum as each output position advances. Both filter widths
preserve the rounded weighted sums from the VP9 reconstruction process.
[VP9 specification](https://storage.googleapis.com/downloads.webmproject.org/docs/vp9/vp9-bitstream-specification-v0.7-20170222-draft.pdf)

In the earlier 8-bit 720p profile, 955 of 2,410 decoder leaves (39.6%) were
in deblocking. Sampling the 10- and 12-bit inputs in separate Native AOT
processes found 729 of 2,090 leaves (34.9%) and 367 of 950 (38.6%).
[8-bit profile](../2026-12-06-vp9-sustained/profile-p1-after.json) ·
[10-bit profile](bosphorus-p2-before-profile.json) ·
[12-bit profile](bosphorus-p3-before-profile.json)

After the change, deblocking accounted for 554 of 2,008 samples (27.6%)
on the same 8-bit input. The separate sampling run produced the same complete
framehash file. [Updated 8-bit profile](bosphorus-p1-after-profile.json)

## Complete decode measurements

Both Mediana builds use .NET 11 Linux x64 Native AOT. Each series ran five
alternating fresh-process pairs with FFmpeg 6.1.1. Both implementations had
the same two physical P cores available (CPUs 2 and 4 on an Intel Core
i5-12450H). FFmpeg used two decoder threads and one raw-video output thread.
The source and framehash output stayed on RAM-backed storage throughout
each timed decode. Each row reports a median and the observed range.

The previous Mediana build (`fefe9a9b`) is the one used for the
[interpolation measurements](../2026-12-06-vp9-sustained/README.md). The
updated build is `8aa45e45`. FFmpeg values are from the series paired with
the updated build.

| Input | Decoder | CPU (s) | Elapsed (s) | Peak RSS (MB) |
| --- | --- | ---: | ---: | ---: |
| Foreman CIF | FFmpeg | 0.466 (0.463–0.514) | 0.282 (0.282–0.395) | 58.7 (58.6–59.3) |
| Foreman CIF | Mediana before | 1.455 (1.440–1.548) | 1.440 (1.422–1.527) | 24.0 (23.6–24.4) |
| Foreman CIF | Mediana after | 1.218 (1.196–1.238) | 1.208 (1.177–1.223) | 23.7 (22.9–24.0) |
| Bosphorus 720p | FFmpeg | 1.515 (1.512–1.530) | 1.069 (0.990–1.083) | 95.9 (95.4–96.1) |
| Bosphorus 720p | Mediana before | 4.718 (4.691–4.726) | 4.711 (4.683–4.719) | 41.0 (40.8–41.5) |
| Bosphorus 720p | Mediana after | 3.898 (3.888–3.988) | 3.905 (3.892–3.981) | 41.3 (40.8–41.3) |
| Bosphorus 1080p | FFmpeg | 3.125 (3.122–3.173) | 2.194 (2.065–2.225) | 148.5 (148.4–148.9) |
| Bosphorus 1080p | Mediana before | 6.248 (6.120–6.337) | 6.240 (6.112–7.090) | 64.1 (63.3–64.2) |
| Bosphorus 1080p | Mediana after | 5.399 (5.393–5.498) | 5.400 (5.386–5.497) | 63.8 (63.7–64.1) |
| Bosphorus 540p | FFmpeg | 1.500 (1.485–1.521) | 1.136 (1.073–1.310) | 99.9 (99.4–100.3) |
| Bosphorus 540p | Mediana before | 2.849 (2.829–2.908) | 2.845 (2.825–2.899) | 42.1 (39.1–42.3) |
| Bosphorus 540p | Mediana after | 2.427 (2.408–2.473) | 2.422 (2.402–2.629) | 42.5 (38.9–42.5) |

Mediana used 13.6–17.4% less CPU than the previous build. Median peak RSS
changed by less than 0.4 MB on each input. The complete four-second 720p
stream decoded and hashed in 3.89–3.98 s across the five runs.

The two Mediana builds produced identical framehash files with timestamps
and durations on all 20 runs. All 660 native picture hashes match FFmpeg.
The existing [WebM cadence comparison](../2026-12-06-vp9-sustained/clock-checks.jsonl)
records the difference between the container's millisecond clock and the
declared frame period. All 130 native picture hashes and presentation
timestamps also match on the eleven FATE Profile 1–3 WebM inputs.
[FATE checks](validation-fate.jsonl)

[Process measurements](measurements.jsonl) · [Validation](validation.jsonl) ·
[Input fingerprints and commands](metadata.json)
