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

- `millers_crossing_4.0.ac3` has a concentrated discrepancy in zero-based
  PCM block 233. Mediana versus FFmpeg has a block maximum error of 0.10328
  and RMS error of 0.01622. FFmpeg with `-cons_noisegen 1` versus its default
  noise setting gives 0.000627 and 0.000135 for the same block. The tabulated
  performance comparison for this input remains open while the discrepancy
  is investigated.
- The complete Serenity 5.1 input also has localized differences. Three
  256-sample blocks account for 78.5% of the squared PCM error, with a
  maximum sample error of 0.17685. Its matched-output benchmark remains open.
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
are in milliseconds, and peak RSS is in decimal MB. Timing observations
for the two localized discrepancies are retained in the individual records.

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
| `ac3-decode-samples-51` | 122.2 / 131.4 / 54.0 | 301.5 / 278.9 / 15.7 |
| `eac3-decode-track` | 41.6 / 42.1 / 53.9 | 24.5 / 18.6 / 13.4 |
| `eac3-decode-fate-spx-stereo` | 56.9 / 67.2 / 53.7 | 63.0 / 46.3 / 14.3 |
| `eac3-decode-fate-spx-51` | 38.6 / 38.8 / 53.5 | 20.0 / 17.0 / 13.6 |
| `eac3-decode-fate-mixed-71` | 51.9 / 52.8 / 53.9 | 70.1 / 65.5 / 14.0 |

[Individual process measurements](measurements.jsonl) ·
[Full PCM validation](validation.jsonl) · [Input digests and commands](metadata.json)

## Decoder profile

A separate Serenity run sampled Native AOT stacks with GDB at randomized
3–7 ms intervals. Synthesis appeared in 34 of 73 AC-3 stack observations and
bit allocation was the leaf in 11. The PCM SHA-256 matches Mediana's three
timed outputs. [Stack sample counts](profile.json)
