# Representative performance comparisons

The [format catalog](../formats/README.md) tracks implementation by variant.
These tables track representative workloads, including longer cases where they
exercise different costs. Decode and encode are separate rows. Partial format
coverage can have a verified result for a specific input. Pending comparisons
show an empty result.

## Workloads

- Video decoding · [H.264](video-avc.md) · [H.264 Annex B](video-avc-annexb.md) ·
  [AV1 Main](video-av1.md) · [AV1 High, Professional and scalability](video-av1-profiles.md) ·
  [MPEG video](video-mpeg.md) · [VP8 and VP9](video-vpx.md) ·
  [Intra-frame codecs](video-intra.md) · [HEVC and other codecs](video.md)
- [Video encoding and transcoding](video-encoding.md)
- [Audio codecs and processing](audio.md)
- [Images and animation](images.md)
- [Containers and packet framing](containers.md)
- Streaming · [Ordinary comparisons](streaming.md) ·
  [Heavy comparisons](streaming-heavy.md) · [Optimization measurements](streaming-optimizations.md)
- [Documents and graphics](rendering.md)

## Additional benchmark reports

[Reports by workload](reports.md) include baseline series, profiling and
before-and-after measurements.

## Measurement contract

[Measurement and validation methodology](methodology.md) covers comparable
inputs, process metrics and decoded output checks.

## Table sources

[Workload definitions](cases.csv) · [Measured medians](results.csv)

Update the CSV and its linked evidence, then run `python3 tools/format-catalog.py`.
Run it with `--check` to verify the generated pages.
