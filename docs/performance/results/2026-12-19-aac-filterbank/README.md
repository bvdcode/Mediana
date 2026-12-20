# AAC decoding on performance and efficiency cores

[1,380 runs](runs.csv) · [Medians and ranges](measurements.csv) · [Paired ratios](paired.csv) · [135 follow-up runs](check-jit.csv) · [Mediana output](validation.csv) · [ManagedCodecs output](peer.csv)

Mediana `be733bcd` reduced full-file time compared with `61a5219e` by 7.4% on a performance core (P) and 6.5% on an efficiency core (E) with JIT. Native AOT time fell by 10.3% and 7.9% respectively. Median managed allocation volume was unchanged. Peak working set moved by less than 0.5% in each group.

## Full files

The 19 timed inputs contain 9,756 frames and 25,530,368 float samples across channels. With JIT on P, Mediana took 14.4% less time than ManagedCodecs 0.19.0 across inputs. Native AOT on P was close in aggregate, with a 0.2% difference and 48 of 95 pairs finishing sooner. On E, Mediana took 2.4% longer with JIT and 7.4% longer with Native AOT. Managed allocations were approximately 4% of the reference volume and peak working set was 12–31% lower.

Divide each Mediana measurement by its reference in the same round. Take the median across five rounds per input, then across inputs with equal weight. A ratio below one favors Mediana. The final two columns count inputs with a lower median elapsed ratio and individual pairs with lower elapsed time.

| Core | Runtime | Reference | Elapsed | CPU time | Allocated | Peak RSS | Faster inputs | Faster pairs |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| P | JIT | Mediana before | 0.926 | 0.926 | 1.000 | 1.001 | 14/19 | 65/95 |
| P | JIT | ManagedCodecs | 0.856 | 0.856 | 0.039 | 0.876 | 19/19 | 84/95 |
| P | AOT | Mediana before | 0.897 | 0.897 | 1.000 | 1.001 | 19/19 | 83/95 |
| P | AOT | ManagedCodecs | 1.002 | 1.002 | 0.044 | 0.689 | 9/19 | 48/95 |
| E | JIT | Mediana before | 0.935 | 0.935 | 1.000 | 1.001 | 16/19 | 72/95 |
| E | JIT | ManagedCodecs | 1.024 | 1.021 | 0.039 | 0.875 | 8/19 | 39/95 |
| E | AOT | Mediana before | 0.921 | 0.921 | 1.000 | 1.004 | 17/19 | 74/95 |
| E | AOT | ManagedCodecs | 1.074 | 1.076 | 0.044 | 0.693 | 4/19 | 29/95 |

### Elapsed time by profile

Six AAC-LC files produce 1,024 samples per channel per frame. Thirteen HE-AAC files produce 2,048, including parametric stereo. The largest remaining group difference is AAC-LC in Native AOT on E. On that core the speech input took 33.1% longer than ManagedCodecs in Native AOT, even after an 11.3% reduction against the earlier Mediana build.

| Core | Runtime | AAC-LC vs before | AAC-LC vs peer | HE-AAC vs before | HE-AAC vs peer |
| --- | --- | ---: | ---: | ---: | ---: |
| P | JIT | 1.017 | 0.761 | 0.920 | 0.859 |
| P | AOT | 0.926 | 0.965 | 0.894 | 1.002 |
| E | JIT | 0.997 | 0.948 | 0.918 | 1.025 |
| E | AOT | 0.925 | 1.151 | 0.921 | 1.046 |

### Repeatability

On P, the five-round JIT comparison measured a 30.8% increase from the previous Mediana build on `pauses.aac`. A [separate 15-round run](check-jit.csv) on P repeated the same warm procedure with three AAC-LC inputs. The elapsed ratios against earlier Mediana were 0.999 for speech with pauses, 0.995 for silence and 1.037 for continuous speech. Relative to ManagedCodecs the ratios were 0.833, 0.332 and 1.008. The large increase on pauses did not repeat. The main run's lead on continuous speech was also absent on repetition. The two runs are reported separately.

## First frame

Four inputs cover mono speech, stereo M4A, HE-AAC stereo and parametric stereo. The first tiered JIT call took 31.7% longer on P and 37.8% longer on E than ManagedCodecs. Native AOT produced the first frame sooner on all four inputs on both cores. Against earlier Mediana the first JIT call moved in opposite directions on the two cores.

| Core | Runtime | Reference | Elapsed | CPU time | Allocated | Peak RSS | Faster inputs | Faster pairs |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| P | JIT | Mediana before | 1.026 | 1.026 | 1.000 | 1.001 | 1/4 | 7/20 |
| P | JIT | ManagedCodecs | 1.317 | 1.316 | 0.437 | 0.942 | 1/4 | 5/20 |
| P | AOT | Mediana before | 1.003 | 1.024 | 1.000 | 1.000 | 2/4 | 8/20 |
| P | AOT | ManagedCodecs | 0.598 | 0.609 | 0.366 | 0.953 | 4/4 | 18/20 |
| E | JIT | Mediana before | 0.959 | 1.005 | 1.000 | 1.001 | 3/4 | 10/20 |
| E | JIT | ManagedCodecs | 1.378 | 1.312 | 0.441 | 0.943 | 1/4 | 6/20 |
| E | AOT | Mediana before | 1.008 | 1.007 | 1.000 | 0.996 | 2/4 | 9/20 |
| E | AOT | ManagedCodecs | 0.438 | 0.441 | 0.366 | 0.951 | 4/4 | 20/20 |

## Selected full-file measurements on E

Each cell shows earlier Mediana / updated Mediana / ManagedCodecs. These are independent medians. A ratio of independent medians can differ from the median of paired ratios, especially on a shared host.

| Runtime | Input | Elapsed ms | CPU ms | Allocated bytes | Peak MiB |
| --- | --- | ---: | ---: | ---: | ---: |
| JIT | lc-speech.aac | 16.45 / 17.89 / 14.35 | 16.46 / 17.89 / 14.35 | 783,720 / 783,720 / 5,787,512 | 49.5 / 49.5 / 53.9 |
| JIT | music-stereo.aac | 107.00 / 95.92 / 90.65 | 107.00 / 95.92 / 90.70 | 541,080 / 541,080 / 15,400,344 | 49.1 / 49.2 / 55.3 |
| JIT | music-ps.aac | 120.59 / 112.65 / 114.04 | 120.60 / 112.66 / 114.05 | 522,104 / 522,104 / 14,832,568 | 49.1 / 49.1 / 55.0 |
| AOT | lc-speech.aac | 23.32 / 20.68 / 15.54 | 23.32 / 20.68 / 15.54 | 783,712 / 783,712 / 5,787,512 | 18.8 / 18.8 / 24.6 |
| AOT | music-stereo.aac | 130.15 / 118.55 / 103.71 | 130.15 / 118.55 / 103.70 | 624,112 / 624,112 / 15,400,536 | 18.2 / 18.2 / 23.2 |
| AOT | music-ps.aac | 162.56 / 144.33 / 148.12 | 162.34 / 144.34 / 148.12 | 562,944 / 562,944 / 14,832,752 | 17.7 / 17.9 / 22.8 |

## Filter bank changes

SBR analysis uses the half-bin shift of the real input. Frequency bins satisfy `X[63-k] = conjugate(X[k])`, so the even bins determine the odd bins. Folding the two halves before the FFT reduces the work array from 64 to 32 complex doubles and saves 512 bytes of stack space. Both the scalar and SIMD paths use the same symmetry. Synthesis accumulates four independent vectors during one traversal of the history window, preserving the addition order within each sample. The PCM writer can also narrow mono and stereo samples with SSE2 on x64 when AVX is unavailable.

## Output checks

Across 21 inputs Mediana produced 9,976 frames and 26,431,488 float samples counting all channels. The updated decoder returned byte-identical PCM and timestamps across six x64 configurations. These were JIT with default instructions, JIT with AVX2 disabled, JIT with AVX disabled, JIT without hardware intrinsics, Native AOT and a separate Native AOT executable built without the reference packages.

All Mediana timestamps match the earlier build. Relative to that build, 49 sample values changed after rounding to float32. They comprise 44 in `attack-ps.aac`, one in `speech-mono.aac` and four in `tonal.aac`. The largest difference was 1.49 × 10⁻⁸. The peak error and signal-to-error ratio to four decimal places remained unchanged for each input.

The comparison uses untrimmed interleaved float32 PCM from FFmpeg 6.1.1. Use `-ignore_editlist 1` for M4A and the first reference channel for mono output. The [changing-parameter control](../../../../tests/Mediana.Tests/Data/AacPs/README.md) uses its supplied mathematical reference. Compute the ratio in dB as `10 log10(sum(reference²) / sum((output - reference)²))`. Exact matches are marked `exact`.

The two [previously identified exceptions](../2026-12-19-he-aac/README.md#output-verification) remain in output checks only. ManagedCodecs rejects the six-patch SBR input and scored 14.17 dB on the changing-parameter control. For the 19 timed files both decoders agree on frame counts, samples per channel, rates and channel counts. ManagedCodecs produced the same output in JIT and Native AOT. Clock hashes are specific to each API. Mediana records timestamp, rational time base and frame length. The reference records packet PTS and frame length.

## Reproduction

1. Use the [21 inputs and preparation commands](../2026-12-19-aac-startup/README.md#reproduction). Verify each input SHA-256 against [validation.csv](validation.csv). Use the recorded file names and repetition counts in [runs.csv](runs.csv).
2. Build Mediana `61a5219e` and `be733bcd` in Release on Linux x64 using SDK 11.0.101, .NET 11.0.1, runtime async and ManagedCodecs.Aac and ManagedCodecs.Containers 0.19.0. For Native AOT publish with `-r linux-x64 -p:PublishAot=true` and the default instruction set.
3. On an Intel Core i5-12450H pin each process to one logical CPU with `taskset -c 2` (P) or `taskset -c 8` (E). Set `DOTNET_PROCESSOR_COUNT=1`. Run the three readers in separate processes in the order recorded in each of five rounds. The host was shared. The two core types are separate measurements on one processor.
4. Preload the same bytes in a seekable memory stream, register both container readers and the AAC decoder, then time session creation through disposal. Use `OpenAudioAsync` and `ReadFrameAsync` for Mediana, and `AdtsDemuxer` or `Mp4Demuxer` with `AacDecoder` for ManagedCodecs. Consume the first sample of every frame in its native layout. Conversion for waveform checks runs separately.
5. For a warm file, disable JIT tiering, read to EOF once per repetition, run one untimed batch and collect garbage. Take the median of five batches per metric after dividing each batch by its repetition count. For first output, enable JIT tiering and stop after one frame without a warm-up. Both measurements exclude process launch and initial engine registration.
6. Record wall and process CPU time in microseconds, managed allocation deltas from `GC.GetTotalAllocatedBytes(true)` in bytes per session and peak working set from `Process.PeakWorkingSet64` in MiB for the whole process, including setup and warm-up.
