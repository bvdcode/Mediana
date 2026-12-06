# VP9 Profile 0 on FFmpeg FATE

The [FFmpeg FATE VP9 directory](https://fate-suite.ffmpeg.org/vp9-test-vectors/)
contains 214 WebM inputs named `vp90-*.webm` in this snapshot. Each input was
decoded to native YUV frame hashes with FFmpeg 6.1.1 and Mediana Linux x64
Native AOT. The [inventory](inventory.jsonl) identifies the inputs by SHA-256
and records both decoder outcomes.

## Segmentation map retention

Two streams exposed a defect in maintaining the picture's segmentation state.

| Input | Before the fix | After the fix |
| --- | --- | --- |
| `vp90-2-segmentation-sf-akiyo.webm` | Decoder reported a truncated arithmetic partition | All 25 visible frames match the reference hashes and PTS |
| `vp90-2-trac4359.webm` | Two of four visible frames differed | All four frame hashes, PTS and durations match the reference |

Section 8.1 of the [VP9 specification](https://storage.googleapis.com/downloads.webmproject.org/docs/vp9/vp9-bitstream-specification-v0.7-20170222-draft.pdf)
advances the previous segmentation map only when the coded picture enables its
update. An inter block can take the minimum segment ID among multiple entries
in the previous map. Persisting the block's resulting ID over that whole area
loses necessary entries when a later picture uses a different block layout.

Mediana retains the map independently of the previous picture's motion and
filter state. A picture with no map update leaves the retained entries intact.
The map uses one byte per padded 8 × 8 cell and is allocated on the first
explicit update. It resets with independent pictures, error-resilient pictures
and changes in coded geometry. Both vectors include a hidden picture followed
by inter pictures that use the retained map.

The `trac4359` input is part of the [pinned strict FATE regression manifest](../../../../benchmarks/Mediana.MediaComparison/workloads-fate.json).
The Akiyo input has eight known duration differences because Mediana uses
consecutive timestamps and FFmpeg writes a 33 ms duration for every frame.
The last Akiyo frame has no declared duration in Mediana's output.

## Complete Profile 0 inventory

Prepare the selected tracks with the comparison runner's existing corpus tool.

```sh
python3 benchmarks/Mediana.MediaComparison/prepare_video_corpus.py \
  --inputs <fate-vp9-directory> --glob 'vp90-*.webm' \
  --source 'FFmpeg FATE VP9 Profile 0' --pin-inputs --output <manifest>
```

Before the segment map change (`8aa45e45`), Mediana completed 213 files,
and one had different pixels. After the change (`f84d4d63`), Mediana and
FFmpeg both decoded all 214 completely and all 1,897 native
picture hashes match. In a separate presentation-clock check, 9
PTS differed (maximum 0.666666 ms), 553 known
durations differed, and 212 durations were unavailable.
All nine PTS differences occur in `vp90-2-trac3849.webm`. The full frame
hashes, PTS and durations agree on one input.

## Paired measurements of the two regressions

Five alternating fresh-process pairs per input share CPUs 2 and 4 on an
Intel Core i5-12450H. FFmpeg uses two decoder threads and one output thread.
Both processes use RAM-backed inputs and outputs. The table records medians
and the observed range in parentheses.

| Input | Decoder | CPU (ms) | Elapsed (ms) | Peak RSS (MB) |
| --- | --- | ---: | ---: | ---: |
| Akiyo | FFmpeg | 53.2 (50.8–56.8) | 51.7 (49.8–54.6) | 57.9 (57.5–58.6) |
| Akiyo | Mediana | 30.1 (27.2–31.7) | 29.6 (27.2–36.8) | 19.9 (19.5–20.1) |
| Trac 4359 | FFmpeg | 94.6 (85.8–100.2) | 83.8 (82.0–100.0) | 65.0 (64.2–65.2) |
| Trac 4359 | Mediana | 116.8 (104.5–120.5) | 117.8 (105.0–423.3) | 28.7 (28.4–28.8) |

[Individual measurements](measurements.jsonl) · [Frame validation](validation.jsonl) ·
[Input checksums and commands](metadata.json)
