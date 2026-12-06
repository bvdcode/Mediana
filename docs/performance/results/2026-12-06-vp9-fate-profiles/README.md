# VP9 Profiles 1–3 on FFmpeg FATE

This series decodes all eleven FATE WebM vectors for VP9 Profiles 1–3. The
largest input is 352 × 288. Each input contains ten or twenty visible pictures.
[FATE VP9 vectors](https://fate-suite.ffmpeg.org/vp9-test-vectors/)

| Profile | Inputs | Sample layouts | Pictures |
| --- | ---: | --- | ---: |
| 1 | 3 | 8-bit 4:2:2, 4:4:0 and 4:4:4 | 30 |
| 2 | 2 | 10- and 12-bit 4:2:0 | 20 |
| 3 | 6 | 10- and 12-bit 4:2:2, 4:4:0 and 4:4:4 | 80 |

Five alternating fresh-process pairs per input compare Mediana `1ea0b80f`
(.NET 11 Linux x64 Native AOT) with FFmpeg 6.1.1. Both run on CPUs 2 and 4 of
an Intel Core i5-12450H with RAM-backed inputs and outputs. FFmpeg uses two
decoder threads and one output thread. Both commands hash every visible
native-precision sample. All 130 picture hashes and presentation timestamps
match in every pair.

The containers declare a segment duration and omit `DefaultDuration` and
`BlockDuration`. Mediana derives earlier picture durations from consecutive
timestamps and reports the final picture's duration as unknown. FFmpeg reports
a duration for that picture. [Matroska block duration](https://www.rfc-editor.org/rfc/rfc9559.html#section-5.1.3.5.3)

Mediana peaks at 18.7–21.0 MB versus FFmpeg at 56.7–58.6 MB. The ten-picture
352 × 288 Profile 1 4:4:4 case uses 68.2 ms CPU in Mediana and 47.3 ms in
FFmpeg. All other inputs have lower Mediana CPU medians in this series.
These short comparisons include process startup. [Per-input medians](../../video-vpx.md)

[Process measurements](measurements.jsonl) · [Validation](validation.jsonl) ·
[Inputs and commands](metadata.json) · [EBML timing declarations](ebml-timing.jsonl)
