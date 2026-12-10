# ITU HEVC conformance checks

The [ITU HEVC v1 corpus](https://www.itu.int/wftp3/av-arch/jctvc-site/bitstream_exchange/draft_conformance/HEVC_v1/)
provides elementary bitstreams and expected reconstructed sample digests.
FFmpeg 6.1.1 produced the expected raw YUV MD5 on both the original input and
an MP4 stream copy for all three vectors.

The table records Mediana at `2522c6d7`. The [Main 10 PCM follow-up](../2026-12-10-hevc-itu-pcm/README.md)
verifies `DBLK_A_MAIN10_VIXS_4` after adding PCM coding units.
The [dependent segment follow-up](../2026-12-10-hevc-dependent/README.md)
verifies `WPP_D_ericsson_MAIN_2` and additional Main/Main 10 inputs.

| Bitstream | Profile and dimensions | Frames | Expected YUV MD5 | Mediana decode |
| --- | --- | ---: | --- | --- |
| `INITQP_B_Main10_Sony_1` | Main 10, 416 × 240 | 90 | `f63c71e5f6b9c6ddf2b080524f9f14b1` | All native samples and frame timings match FFmpeg |
| `DBLK_A_MAIN10_VIXS_4` | Main 10, 176 × 144 | 8 | `c4594956bb9e8303f1662f9eb1bcdf50` | PCM coding is unsupported |
| `WPP_D_ericsson_MAIN_2` | Main, 64 × 240 | 48 | `f710612103f386c415be3e6300693451` | Dependent slice segments are unsupported |

## Input preparation

The `INITQP_B_Main10_Sony_1.bit` SHA-256 is
`47a3eeabb3896b0af8f60c7a32475d69047409d609a740ef8b65c50c36c01401`.
It contains 1 I, 45 P and 44 B pictures. For each original bitstream, read
packet positions with `ffprobe -f hevc -show_packets -show_entries packet=pos`
and the corresponding display-order positions with
`ffprobe -f hevc -show_frames -show_entries frame=pkt_pos`. For packet index
`i`, let `p[i]` be the matching zero-based display index. Use a synthetic
25 Hz timeline for the MP4. Shift DTS by `max(i - p[i])` to preserve picture
reordering. The elementary stream has no container timestamps.

Set the `setts` bitstream filter's PTS expression to the sum of
`p[i]*eq(N,i)` terms, DTS to `N-max(i - p[i])` with the computed shift,
duration to `1` and time base to `1/25`. Use FFmpeg with `-f hevc`,
`-map 0:v:0 -c:v copy -avoid_negative_ts disabled` for the stream copy.
The benchmark MP4 has SHA-256
`ffac30425edab8562ed7e02a7b3b19240f4e4942f8572234e22b9643cfeb9ab7`
and contains 409,171 bytes. The official YUV digest compares picture samples.
The per-frame checks separately verify the synthetic MP4 timing.

## Complete Main 10 decode

Mediana `2522c6d7` ran on .NET 11 Native AOT for Linux x64. Five alternating
fresh-process pairs shared two P cores, logical CPUs 2 and 4 on an
Intel Core i5-12450H. FFmpeg used two HEVC decoder threads and one output
thread. Inputs, executables and temporary outputs were on RAM-backed storage.
Each timed command opened the MP4, decoded all 90 frames and wrote native
frame SHA-256 checksums. All hashes, presentation timestamps and durations
matched across pairs.

| Decoder | CPU (s) | Elapsed (s) | Peak RSS (MB) |
| --- | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 0.212 (0.206–0.224) | 0.170 (0.149–0.179) | 75.5 (75.1–76.5) |
| Mediana | 0.429 (0.418–0.453) | 0.425 (0.417–0.450) | 21.2 (21.2–21.8) |

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Run metadata](metadata.json) · [Video comparisons](../../video.md#hevc-decode-itu-main10-initqp)
