# DTS Core decoding and vectorized synthesis

[Audio workloads](../../audio.md) · [DTS Core API and coverage](../../../dts.md)

The DTS synthesis filter processes two adjacent output phases in a 128-bit
vector. The filter accumulates each phase in its original tap order, and the
scalar path uses the same history and channel layout. Both builds emit identical
PCM in the timed comparisons.

## Inputs and measurement

The complete 48 kHz 4.0 track comes from the original
[Scissorhands Matroska sample](https://samples.ffmpeg.org/A-codecs/DTS/Edward.Scissorhands.x264.DTS-4.0-48_24.mkv).
The 48 kHz 5.1 control uses the first 20 seconds of the independent
[FFmpeg Samples Core stream](https://samples.ffmpeg.org/A-codecs/DTS/dts/5.1%2024bit.dts)
with its compressed packets copied to audio-only Matroska.

Five pairs alternate execution order on logical CPU 2 of an Intel Core
i5-12450H. Mediana `df6906d5` and `e21c5f83` use .NET 11 Linux x64 Native AOT.
Each process opens Matroska, decodes the full selected track and writes
interleaved little-endian Float32 PCM. FFmpeg 6.1.1 uses one decoder thread and
regenerates export timestamps from sample counts because the 4.0 source has
nonmonotonic timestamps. This preserves the original sequences of samples.
The validator permutes the FFmpeg channels to coded DTS order after timing.

## Compared with FFmpeg

Timing entries are median CPU s / elapsed s / peak RSS MB. PCM errors are
in normalized Float32 units.

| Input | FFmpeg DTS | Mediana | Samples per channel | Maximum absolute error |
| --- | ---: | ---: | ---: | ---: |
| Scissorhands 4.0 | 0.253 / 0.254 / 58.8 | 0.449 / 0.449 / 22.5 | 3,697,152 | 2.86e-06 |
| DTS 5.1 | 0.094 / 0.095 / 56.2 | 0.158 / 0.159 / 21.8 | 960,000 | 1.91e-06 |

## Before and after synthesis changes

| Input | Previous Mediana | 128-bit filter | CPU change |
| --- | ---: | ---: | ---: |
| Scissorhands 4.0 | 0.592 / 0.592 / 22.5 | 0.448 / 0.449 / 22.7 | -24.2% |
| DTS 5.1 | 0.197 / 0.198 / 21.8 | 0.152 / 0.152 / 21.9 | -23.2% |

All PCM bytes match between the Mediana builds for both inputs. Only the
first process pair for each workload needs full decoded sample validation.
The following pairs reproduce the corresponding file fingerprints.

## Profile

Three additional fresh processes per build decode the 4.0 track under GDB
with randomized sample intervals. They produce the same PCM digest, and the
process measurements above exclude the debugger. The profile records all
worker stacks inside DTS frame decoding.

[Profile counts](profile.json) · [Reference process measurements](measurements.jsonl) ·
[Reference sample validation](validation.jsonl) · [Before and after measurements](before-after-measurements.jsonl) ·
[Before and after validation](before-after-validation.jsonl) · [Commands, input and build identities](metadata.json)

## Reproduction

Prepare the 5.1 control with `ffmpeg -f dts -i "5.1 24bit.dts" -map 0:a:0 -t 20 -c:a copy dts-51-20s.mka`.
Then run the [recorded commands](metadata.json) on the two inputs. The
`before_dts` command uses the earlier benchmark executable.
