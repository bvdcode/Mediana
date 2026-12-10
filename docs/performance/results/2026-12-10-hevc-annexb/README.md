# HEVC Annex B decode

[HEVC decoding](../../../hevc-decoding.md) · [Video comparisons](../../video.md#hevc-annexb-decode-itu-main10-pcm)

Mediana `c182d980` recognizes a complete opening SPS in an Annex B prefix,
assembles access units from forward-only fragments and decodes them in
display order. The previous build rejected the elementary input at format
recognition. Annex B carries no container timestamps or packet durations.
[H.265 §7.4.2.4.4 and Annex B](https://www.itu.int/rec/T-REC-H.265)

## Complete paired decode

Three alternating fresh-process pairs use .NET 11 Linux x64 Native AOT and
FFmpeg 6.1.1 on logical CPUs 2 and 4 of an Intel Core i5-12450H. FFmpeg uses
two HEVC decoder threads and one output thread. Both processes read the
complete elementary stream from a warm filesystem cache and write native
frame SHA-256 checksums to NVMe. All 332 picture hashes match in each pair.

The three original ITU inputs also match their published full YUV digests.
The Xiph input uses the [Crowd Run Main 10 encode](../2026-12-10-hevc-short-interpolation/README.md#inputs)
and a stream copy with FFmpeg `-map 0:v:0 -c:v copy -bsf:v hevc_mp4toannexb -f hevc`.
The elementary copy contains 7,180,014 bytes. Timing values are medians.

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| ITU Main 10 PCM | 0.061 s / 0.061 s / 72.7 MB | 0.032 s / 0.033 s / 19.3 MB |
| ITU Main 10 INITQP | 0.214 s / 0.164 s / 78.5 MB | 0.340 s / 0.340 s / 21.5 MB |
| ITU Main dependent WPP | 0.059 s / 0.058 s / 71.9 MB | 0.030 s / 0.029 s / 19.0 MB |
| FATE Main 1080p dependent WPP | 0.781 s / 0.562 s / 137.4 MB | 1.242 s / 1.241 s / 48.8 MB |
| FATE Main 10 tile order | 0.087 s / 0.086 s / 75.1 MB | 0.038 s / 0.038 s / 20.4 MB |
| Xiph Crowd Run Main 10 1080p50 | 4.108 s / 2.508 s / 210.4 MB | 6.889 s / 6.879 s / 87.2 MB |

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Source hashes and commands](metadata.json)

## FATE coverage

The [FATE HEVC conformance directory](https://fate-suite.ffmpeg.org/hevc-conformance/)
contains 188 inputs in this snapshot. This pass selects the 64 smallest,
ordered by file size then filename, from 4,255 to 53,402 bytes.

- 49 inputs produce all 1,822 native frame hashes in the same order as FFmpeg.
- 14 inputs stop in Mediana and complete in FFmpeg. The diagnostics cover
  profile declarations, range-extension tools, sample bit depth, sequence
  extensions and missing short-term references.
- `EXT_A_ericsson_3.bit` stops in both decoders. FFmpeg reports an SPS overread.

[Per-file hashes, frame counts and diagnostics](fate-coverage.jsonl)
