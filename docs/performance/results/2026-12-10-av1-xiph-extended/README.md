# Sustained AV1 High and Professional decode on Xiph Hearthstone

[AV1 profiles and scalability](../../video-av1-profiles.md) · [AV1 reports](../../reports-av1.md)

Two MP4 inputs use the first 300 pictures after resampling Xiph Hearthstone
to 1280×720 at 30 fps. One uses High 10-bit planar RGB and the other uses
Professional 10-bit 4:2:2. FFmpeg 6.1.1 with libaom 3.8.2 prepares both inputs
at CRF 28 with a GOP of 60. [Source and encoding commands](source.json)

Three alternating fresh-process pairs use logical CPUs 2 and 4 on an Intel
Core i5-12450H with Ubuntu 24.04 x64. Mediana runs as .NET 11 Native AOT at
`841611c6`. FFmpeg 6.1.1 uses libdav1d 1.4.1 with one decoder thread. Both
commands read the complete MP4 and write native frame hashes. The validator
checks all 300 picture hashes, presentation timestamps and durations after
each pair. All hashes and timing values match in every repetition.

| 720p30 workload | MP4 bytes | Decoded sample bytes | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| High 10-bit RGB | 4,845,087 | 1,658,880,000 | 5.622 s / 4.657 s / 166.5 MB | 11.866 s / 11.916 s / 90.6 MB |
| Professional 10-bit 4:2:2 | 2,100,266 | 1,105,920,000 | 3.705 s / 3.065 s / 128.3 MB | 8.539 s / 8.532 s / 70.0 MB |

Values are medians. Mediana uses 2.11× and 2.30× the reference CPU time,
2.56× and 2.78× the elapsed time, and approximately 55% of peak RSS,
respectively.

[Individual measurements](measurements.jsonl) · [Metric ranges](ranges.csv) ·
[Frame and timing checks](validation.jsonl) · [Input hashes and decode commands](metadata.json)
