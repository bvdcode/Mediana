# Complete VP9 decoding on Foreman and Bosphorus

The 300-frame [Xiph Derf Foreman CIF sequence](https://media.xiph.org/video/derf/y4m/foreman_cif.y4m)
uses 352 × 288 at 30000/1001 fps. Its Y4M SHA-256 is
`b0e3c35eff9fe1da91521a02eb9f0e3ef4bc5aec341ecef1567cd87f1711267b`.
The 120-frame [UVG Bosphorus clip](../2026-12-06-av1-uvg/bosphorus-input.json)
uses every fourth frame of the first four seconds of the 1080p120 source.

Prepare the four WebM inputs with FFmpeg 6.1.1 and libvpx VP9.

```sh
encode() {
    taskset -c 2,4 ffmpeg -nostdin -v error -xerror -i "$1" -an \
        -vf "scale=$3:flags=lanczos,setsar=1" -filter_threads 2 \
        -c:v libvpx-vp9 -profile:v "$5" -pix_fmt "$4" -b:v 0 \
        -crf 30 -deadline good -cpu-used 4 -threads 2 -row-mt 1 \
        -tile-columns "$6" -g 120 -lag-in-frames 16 -auto-alt-ref 1 \
        -map_metadata -1 -fflags +bitexact "$2.webm"
}
encode foreman_cif.y4m foreman-p1 352:288 yuv444p 1 0
encode bosphorus-1080p30-4s.y4m bosphorus-p1 1280:720 yuv444p 1 1
encode bosphorus-1080p30-4s.y4m bosphorus-p2 1920:1080 yuv420p10le 2 1
encode bosphorus-1080p30-4s.y4m bosphorus-p3 960:540 yuv444p12le 3 0
```

| Input | VP9 profile and layout | WebM SHA-256 |
| --- | --- | --- |
| Foreman | 1, 8-bit 4:4:4 | `2c3e954dad56388e8cad3026939cec78a5674c69148753bcc892719a0f8180e4` |
| Bosphorus 720p | 1, 8-bit 4:4:4 | `4e2b54e7aae5a401bbe4a95b4893c7d2e9084588d6478079a15fea5a150264dd` |
| Bosphorus 1080p | 2, 10-bit 4:2:0 | `c7930ebb1a622b889d5d14426565ba9419df850a3cb3d26b785ef8fbebf0b963` |
| Bosphorus 540p | 3, 12-bit 4:4:4 | `4ecb1ab5f696371fca33f4c7a753f4b97631bc696c84cea48ec6fe4afde7984b` |

## Measurement

Five alternating fresh-process pairs per input compare Mediana
(`.NET 11` Linux x64 Native AOT) with FFmpeg 6.1.1. Both commands run on CPUs 2
and 4 of an Intel Core i5-12450H with RAM-backed inputs and outputs.
FFmpeg uses two decoder threads and one output thread. Both commands decode
and hash every visible native-precision sample.

All 660 native picture hashes match FFmpeg. For these WebM inputs the
Matroska presentation index reconstructs the regular cadence from the
declared `DefaultDuration` while FFmpeg reports millisecond block clocks.
PTS differ by at most 0.501 ms. Mediana reports a 33.366666 ms duration
for Foreman and 33.333333 ms for Bosphorus. The reference reports 33 ms
for both. [Clock comparison](clock-checks.jsonl)

## Motion interpolation

Three separate GDB sampling runs on the 720p 4:4:4 Bosphorus input produced
3,796 decoder observations at randomized 3–7 ms intervals. Motion prediction
accounted for 1,986 leaves (52.3%), and the loop filter accounted for 994
leaves (26.2%) across filter traversal and kernels.
[Baseline stack samples](profile-p1-before.json)

When horizontal samples share a subpixel phase, Mediana applies the eight
taps to four consecutive pixels with `Vector128<int>`. The vertical pass
uses that same kernel on four adjacent columns. An integer vertical phase
at unit scale needs only the horizontal pass. The scalar path handles
clamped reference edges, scaled horizontal phases and remaining samples.
The two interpolation passes keep their independent rounding and clipping.

With SIMD interpolation, 749 of 2,410 decoder samples were inside inter
prediction (31.1%, down from 53.2%). The loop filter was the largest group
of leaves with 955 samples (39.6%).
[Updated stack samples](profile-p1-after.json)

## Results

Mediana before uses `1ea0b80f` and Mediana after uses `fefe9a9b`. The
FFmpeg medians below come from the series paired with Mediana after.
Values are medians with the observed range in parentheses.

| Input | Decoder | CPU (s) | Elapsed (s) | Peak RSS (MB) |
| --- | --- | ---: | ---: | ---: |
| Foreman CIF | FFmpeg | 0.467 (0.461–0.523) | 0.293 (0.279–0.308) | 58.8 (58.6–59.2) |
| Foreman CIF | Mediana before | 2.108 (2.057–2.169) | 2.087 (2.042–2.155) | 23.9 (23.6–24.6) |
| Foreman CIF | Mediana after | 1.455 (1.440–1.548) | 1.440 (1.422–1.527) | 24.0 (23.6–24.4) |
| Bosphorus 720p | FFmpeg | 1.527 (1.522–1.569) | 1.026 (0.958–1.065) | 96.2 (95.6–96.4) |
| Bosphorus 720p | Mediana before | 6.874 (6.744–6.951) | 6.867 (6.738–6.943) | 41.3 (40.9–41.5) |
| Bosphorus 720p | Mediana after | 4.718 (4.691–4.726) | 4.711 (4.683–4.719) | 41.0 (40.8–41.5) |
| Bosphorus 1080p | FFmpeg | 3.134 (3.116–3.155) | 2.226 (2.184–2.484) | 148.0 (148.0–148.4) |
| Bosphorus 1080p | Mediana before | 8.605 (8.492–8.660) | 8.597 (8.485–8.656) | 64.0 (63.4–64.1) |
| Bosphorus 1080p | Mediana after | 6.248 (6.120–6.337) | 6.240 (6.112–7.090) | 64.1 (63.3–64.2) |
| Bosphorus 540p | FFmpeg | 1.493 (1.484–1.619) | 1.131 (1.041–1.297) | 100.3 (99.5–100.5) |
| Bosphorus 540p | Mediana before | 4.194 (4.039–4.258) | 4.197 (4.117–4.305) | 42.5 (41.9–45.9) |
| Bosphorus 540p | Mediana after | 2.849 (2.829–2.908) | 2.845 (2.825–2.899) | 42.1 (39.1–42.3) |

Mediana CPU fell by 27.4–32.1% with median peak RSS changing by less than
0.5 MB on each input. The optimized decoder uses 1.91–3.12× the CPU time
and 40.8–43.3% of the peak RSS of the two-thread FFmpeg reference.

Mediana produced identical framehash files before and after, including
timestamps and durations, in all 20 pairs. A separate run on all eleven
short FATE Profile 1–3 vectors still matches all 130 picture hashes
and presentation timestamps. [FATE validation](validation-fate.jsonl)

[Before measurements](measurements-before.jsonl) · [After measurements](measurements.jsonl) ·
[Before validation](validation-before.jsonl) · [After validation](validation.jsonl) ·
[Before commands](metadata-before.json) · [After commands](metadata.json)
