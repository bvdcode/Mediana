# AC-3 and E-AC-3 corpus decode

The [FATE AC-3](https://fate-suite.ffmpeg.org/ac3/) and
[FATE E-AC-3](https://fate-suite.ffmpeg.org/eac3/) inputs cover four-channel AC-3,
stereo and 5.1 spectral extension and a 7.1 programme with a legacy main
component. [FFmpeg Samples](https://samples.ffmpeg.org/A-codecs/AC3/) supplies the
complete Monsters Inc stereo AC-3, Canyon 5.1 AC-3 and Serenity 5.1 E-AC-3.
Input names, sizes and SHA-256 digests are in [run metadata](metadata.json).

Mediana `d5c8b567` used .NET 11 Native AOT on Linux x64. FFmpeg 6.1.1 used its
native AC-3 and E-AC-3 decoders. Three alternating fresh-process pairs per input
shared logical CPUs 2 and 4 of an Intel Core i5-12450H. Inputs and outputs were
RAM-backed. Each process indexed or demuxed the original elementary stream,
decoded through EOF and wrote native interleaved Float32 PCM. Line-mode dynamic
range compression and FFmpeg target-level scaling were disabled.

The validator compares all samples at 48 kHz after permuting the reference
channels into coded speaker order. This permutation runs outside the timed
processes. SNR uses the independent decoder output as the reference and
includes differences from noise generation and output clipping.

## Mixed 7.1 programme

`the_great_wall_7.1.eac3` starts each frame set with a 2,304-byte AC-3
independent syncframe and a 2,304-byte E-AC-3 dependent syncframe. The
dependent map `0x1a00` replaces the side surrounds and adds the back surrounds.
The raw reader indexes 157 frame sets, each with 1,536 samples per channel.
Mediana and FFmpeg both output 241,152 samples on each of the eight channels.
An AC-3 main is described in
[ETSI TS 102 366, clause E.1.3.1.2](https://www.etsi.org/deliver/etsi_ts/102300_102399/102366/01.04.01_60/ts_102366v010401p.pdf).

## Sample differences and incomplete inputs

- In `millers_crossing_4.0.ac3`, FFmpeg 6.1.1 starts with its overlap state
  marked as downmixed. In PCM block 233, different transform lengths across
  channels trigger an upmix of the saved overlap even though all four native
  channels are already present. A diagnostic FFmpeg build with the initial
  flag cleared reduced the block maximum difference from 0.10328 to 0.000746.
  A separate direct 512-sample IMDCT and windowed overlap-add for the right
  channel reproduced Mediana within `3.65e-9` and the corrected reference
  within `2.28e-8` using each decoder's own spectral coefficients. The
  tabulated timings use the stock FFmpeg build. [FFmpeg AC-3 decoder](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/ac3dec.c) ·
  [ETSI TS 102 366, clause 6.9.4](https://www.etsi.org/deliver/etsi_ts/102300_102399/102366/01.04.01_60/ts_102366v010401p.pdf)
- Serenity carries 13 transient pre-noise events in the front center channel.
  [FFmpeg 6.1.1](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/eac3dec.c#L596-L604)
  reads past their locations and lengths. Mediana applies the correction from
  [ETSI TS 102 366, clause E.2.7](https://www.etsi.org/deliver/etsi_ts/102300_102399/102366/01.04.01_60/ts_102366v010401p.pdf).
  Applying the clause's synthesis buffer and constant-amplitude fades separately
  to the uncorrected Mediana PCM reproduced all 19,662,336 production samples
  byte for byte. The correction changed 9,569 samples. The largest difference
  against FFmpeg fell from 0.17685 to 0.01988 in a diagnostic run without the
  correction. The reported timing compares the normal output of each decoder.
- The Canyon reference peaks at 1.25099 in Float32. The Mediana decoder clips
  its output to the nominal amplitude range. This accounts for the largest
  absolute difference on that sample.
- FATE's `monsters_inc_2.0_192_small.ac3` ends with 160 bytes of a 768-byte
  syncframe. `monsters_inc_5.1_448_small.ac3` ends with 1,440 bytes of a
  1,792-byte syncframe. Their complete prefixes end at byte offsets 99,840
  and 98,560. Mediana rejects the incomplete inputs. FFmpeg outputs the
  complete prefixes.

## Full PCM comparison

Every pair completed with matching sample counts. CPU and elapsed time
are in milliseconds, and peak RSS is in decimal MB. The PCM error metrics
compare the original timed outputs.

| Workload | Channels | Samples per channel | Max error | SNR (dB) |
| --- | ---: | ---: | ---: | ---: |
| `ac3-decode-track` | 2 | 1,440,768 | 0.006054 | 42.06 |
| `ac3-decode-fate-quad` | 4 | 95,232 | 0.1033 | 34.76 |
| `ac3-decode-samples-51` | 6 | 1,823,232 | 0.251 | 41.35 |
| `eac3-decode-track` | 2 | 199,680 | 0.007809 | 41.20 |
| `eac3-decode-fate-spx-stereo` | 2 | 749,568 | 0.008694 | 34.21 |
| `eac3-decode-fate-spx-51` | 6 | 72,192 | 0.03065 | 31.42 |
| `eac3-decode-fate-mixed-71` | 8 | 241,152 | 0.00272 | 46.38 |
| `eac3-decode-samples-51` | 6 | 3,277,056 | 0.1768 | 36.03 |

| Workload | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS |
| --- | ---: | ---: |
| `ac3-decode-track` | 74.2 / 72.2 / 53.5 | 120.2 / 104.3 / 15.1 |
| `ac3-decode-fate-quad` | 39.0 / 39.8 / 54.3 | 18.8 / 17.4 / 13.5 |
| `ac3-decode-samples-51` | 122.2 / 131.4 / 54.0 | 301.5 / 278.9 / 15.7 |
| `eac3-decode-track` | 41.6 / 42.1 / 53.9 | 24.5 / 18.6 / 13.4 |
| `eac3-decode-fate-spx-stereo` | 56.9 / 67.2 / 53.7 | 63.0 / 46.3 / 14.3 |
| `eac3-decode-fate-spx-51` | 38.6 / 38.8 / 53.5 | 20.0 / 17.0 / 13.6 |
| `eac3-decode-fate-mixed-71` | 51.9 / 52.8 / 53.9 | 70.1 / 65.5 / 14.0 |
| `eac3-decode-samples-51` | 576.4 / 578.3 / 54.3 | 885.6 / 831.5 / 21.9 |

[Individual process measurements](measurements.jsonl) ·
[Full PCM validation](validation.jsonl) · [Input digests and commands](metadata.json)

## Decoder profile

A separate Serenity run sampled Native AOT stacks with GDB at randomized
3–7 ms intervals. Synthesis appeared in 34 of 73 AC-3 stack observations and
bit allocation was the leaf in 11. The PCM SHA-256 matches Mediana's three
timed outputs. [Stack sample counts](profile.json)
