# H.264 frame number gaps in ITU AVCv1

[Annex B comparisons](../../video-avc-annexb.md) · [AVC reports](../../reports-avc.md) ·
[Original AVCv1 and FRExt inventory](../2026-12-06-avc-itu/README.md)

Mediana processes gaps permitted by the sequence parameter set before decoding the
current picture. Inferred short-term references participate in sliding-window
marking and list construction. They allocate no decoded sample surfaces and are
never emitted as pictures. A list entry for an inferred reference is unavailable
for motion prediction. POC type 0 B lists omit such entries. POC types 1 and 2
derive an order for them using the frame number and its wrap offset.
[ITU-T H.264 sections 8.2.1, 8.2.4 and 8.2.5.2](https://www.itu.int/rec/T-REC-H.264-202606-I/en)

## Independent decode

All 900 pictures in the three original TANDBERG streams match both FFmpeg 6.1.1
and the reconstructed ITU YUV. MR3 uses POC type 2, MR4 type 0 and MR5 type 1.
The same MR4 bitstream in AVI produces the same pictures, durations and relative
PTS as FFmpeg. Mediana follows the 25 Hz AVI timeline starting at zero. FFmpeg's
first output frame is at 0.4 seconds and all its subsequent frames retain that offset.

Five alternating fresh-process pairs run per case on one performance core of an
Intel Core i5-12450H. Mediana uses Linux x64 .NET 11 Native AOT. Both engines read
to EOF and produce native frame hashes. FFmpeg uses one decoder thread and one
rawvideo output thread. Values are medians.

| Input | Encoded bytes | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| MR3_TANDBERG_B | 252,570 | 300 | 117.3 ms / 122.7 ms / 59.4 MB | 91.8 ms / 92.3 ms / 22.5 MB |
| MR4_TANDBERG_C | 382,111 | 300 | 114.2 ms / 115.5 ms / 59.9 MB | 91.5 ms / 92.0 ms / 22.5 MB |
| MR5_TANDBERG_C | 382,496 | 300 | 115.1 ms / 116.5 ms / 60.4 MB | 99.8 ms / 100.8 ms / 22.4 MB |
| MR4 remuxed to AVI | 395,174 | 300 | 114.9 ms / 116.4 ms / 60.1 MB | 97.2 ms / 98.1 ms / 23.3 MB |

## Previously supported streams

The two decoder builds produce identical frame hash output in the timing controls.
The current build also reproduces all 18,875 previously verified output picture
hashes from 189 original AVCv1 and FRExt inputs.

| Input | Encoded bytes | Pictures | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| HPCALQ_BRCM_B | 2,332,978 | 300 | 750.7 ms / 752.3 ms / 26.6 MB | 754.6 ms / 758.3 ms / 26.6 MB |
| CAMACI3_Sony_C | 71,613 | 17 | 46.1 ms / 50.0 ms / 20.6 MB | 47.1 ms / 48.1 ms / 20.7 MB |

[Input manifest](inputs.jsonl) · [Measurements](measurements.jsonl) ·
[Frame checks](validation.jsonl) · [Per-file regression](regression.jsonl) ·
[Build and run settings](metadata.json)

## Reproduction

Extract the originals listed in the manifest from the [ITU AVCv1 archives](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/AVCv1/).
The AVI case assigns one evenly spaced 25 Hz timestamp per original access unit.

```sh
ffmpeg -v error -xerror -i MR4_TANDBERG_C.264 -map 0:v:0 -an -c copy \
  -bsf:v 'setts=pts=N:dts=N:duration=1:time_base=1/25' mr4.avi

taskset -c "$cpu" Mediana.OperationComparison video-corpus input.264 mediana.framehash 0
taskset -c "$cpu" ffmpeg -nostdin -v error -xerror -threads 1 -i input.264 \
  -map 0:v:0 -an -threads 1 -c:v rawvideo -fps_mode passthrough -f framehash reference.framehash
```
