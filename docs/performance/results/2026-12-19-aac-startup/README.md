# AAC session startup and memory

[JIT medians and ranges](measurements.csv) · [480 JIT runs](runs.csv) · [Native AOT medians and ranges](aot-measurements.csv) · [360 Native AOT runs](aot-runs.csv) · [Startup stages](phases.csv) · [Output checks](validation.csv)

This comparison uses Mediana `6a0bae07` as the baseline, Mediana `e0f7ea0b` as the updated decoder and ManagedCodecs 0.19.0 as the peer. The updated decoder initializes forward quantization tables only during encoding, reads window headers without a per-channel descriptor allocation and skips stereo phase mapping when the phase history stays fixed. When a channel has no coded spectral bands, synthesis can emit its previous overlap directly. Mid/side mixing can still populate an otherwise empty channel.

## Comparison

Each ratio is the median of the per-input ratios of elapsed time, CPU time, managed allocations or peak working set. Values below one favor updated Mediana. The last column counts inputs with lower median elapsed time than ManagedCodecs. The two 30-second controls for pauses and silence are included only in warm runs.

| Operation | Inputs | Time vs before | CPU vs before | Time vs peer | CPU vs peer | Allocation vs peer | Peak RSS vs peer | Faster than peer |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| First frame, tiered JIT | 8 | 0.842 | 0.828 | 0.887 | 0.937 | 0.441 | 0.954 | 5 |
| First frame, optimized JIT | 8 | 0.864 | 0.891 | 1.007 | 0.972 | 0.447 | 1.007 | 4 |
| First frame, AOT | 8 | 0.858 | 0.828 | 0.425 | 0.421 | 0.367 | 0.954 | 8 |
| Whole file, cold tiered JIT | 4 | 0.916 | 0.906 | 1.072 | 0.974 | 0.122 | 0.847 | 1 |
| Whole file, cold AOT | 4 | 1.002 | 0.950 | 1.224 | 1.203 | 0.122 | 0.687 | 1 |
| Whole file, warm optimized JIT | 12 | 1.020 | 1.021 | 0.900 | 0.884 | 0.056 | 0.887 | 9 |
| Whole file, warm AOT | 12 | 1.034 | 1.027 | 1.376 | 1.366 | 0.057 | 0.767 | 1 |

### Paired observations

Other jobs ran on the same host. The five JIT rounds took 25.9–84.6 seconds each. For one short stereo input the warm JIT wall time in the updated build ranged from 0.98 to 12.85 ms. Small changes in either direction need a repeat on an idle machine.

The [paired results](paired.csv) divide the updated observation by the reference in the same round, then take the median of five ratios per input. The aggregate below gives each input equal weight. A win means a strictly smaller value. Taking the ratio within a round reduces the effect of changes in host load between rounds and can change the ordering in the table.

- **Startup.** With tiered JIT the updated build reached the first frame sooner in 33 of 40 comparisons against the baseline. The paired median time ratio was 0.869. Both AAC-LC inputs still lost to ManagedCodecs in all five rounds each. With Native AOT, Mediana reached the first frame sooner than ManagedCodecs in 39 of 40 comparisons, with a paired median ratio of 0.418.
- **Memory.** Managed allocations fell in all 60 warm comparisons against the baseline in each runtime. Paired median savings were 5.9% with optimized JIT and 5.5% with AOT. Peak working set changed much less, with paired median savings of 0.7% and 1.4%. First-frame allocations on AAC-LC speech with tiered JIT fell from 454,728 to 387,072 bytes by median.
- **Throughput.** Paired warm wall time ratios against the baseline were 0.999 with optimized JIT and 1.005 with AOT. There is no clear overall speedup on complete files. The silence control took less time in all five rounds in both runtime configurations. With speech and pauses the updated decoder won four of five rounds in each runtime. These controls exercise long runs of uncoded spectral bands.
- **Remaining gap.** Warm elapsed time against ManagedCodecs had a paired median ratio of 0.935 for optimized JIT and 1.320 for AOT. ManagedCodecs led in 50 of 60 warm AOT pairs. A native disassembly of the updated decoder shows 128-bit SSE2 window products in `AacSbrQmf.Analyze` and no separate AVX2 analysis or modulation functions. This observation alone cannot account for the time difference.

### Variability check

In the main run the updated AOT decoder took longer on `speech-mono.aac` than the baseline in five of five rounds. One call took 425 ms of wall time with 126 ms of CPU. A [separate check](confirm.csv) used logical CPU 8, `DOTNET_PROCESSOR_COUNT=1` and six fresh process pairs per input. Each round reversed the order of the two Mediana builds. The updated build won three of six speech pairs. Its median paired ratio was 1.013 for elapsed time and 1.010 for CPU. The optimized JIT checks on `sbr-stereo.aac` and `ps.aac` had paired wall time ratios of 1.001 and 0.944. These 36 observations use a different CPU and are excluded from the main results.

## Selected elapsed times

Each cell contains baseline Mediana / updated Mediana / ManagedCodecs in milliseconds. The warm columns measure a full decode after warmup. All three builds consumed the same number of frames in each row.

| Input | First, tiered JIT | First, Native AOT | Warm, optimized JIT | Warm, Native AOT |
| --- | ---: | ---: | ---: | ---: |
| lc-speech.aac | 91.739 / 88.459 / 57.901 | 1.443 / 1.242 / 2.219 | 11.528 / 12.160 / 13.708 | 25.202 / 26.326 / 17.560 |
| lc-stereo-44.m4a | 154.146 / 179.168 / 106.797 | 1.313 / 1.194 / 2.069 | 0.345 / 0.286 / 0.433 | 0.693 / 0.705 / 0.524 |
| music-stereo.aac | 147.649 / 125.806 / 104.069 | 1.220 / 0.912 / 2.025 | 60.792 / 62.509 / 106.434 | 168.516 / 181.797 / 132.379 |
| speech-mono.aac | 144.321 / 125.499 / 142.548 | 0.971 / 0.747 / 1.897 | 53.886 / 47.055 / 48.822 | 123.519 / 164.556 / 89.238 |
| music-ps.aac | 179.398 / 133.828 / 167.539 | 1.236 / 1.059 / 2.479 | 99.641 / 96.787 / 105.957 | 217.355 / 224.088 / 146.840 |
| ps.aac | 189.216 / 142.416 / 171.986 | 1.232 / 0.945 / 2.449 | 5.907 / 6.685 / 6.282 | 13.558 / 12.567 / 7.110 |
| sbr-stereo.aac | 152.683 / 127.111 / 142.293 | 0.997 / 0.856 / 2.023 | 2.057 / 2.018 / 2.080 | 3.963 / 4.122 / 2.878 |
| WishI-48kSBRPS.aac | 186.038 / 140.013 / 171.115 | 1.106 / 0.977 / 2.643 | 37.564 / 44.341 / 51.662 | 89.634 / 89.213 / 67.852 |
| attack-ps.aac | — | — | 56.922 / 65.767 / 60.238 | 120.284 / 132.197 / 95.900 |
| lc-attacks.aac | — | — | 16.974 / 17.175 / 15.168 | 26.685 / 27.649 / 21.395 |
| pauses.aac | — | — | 10.928 / 11.230 / 15.949 | 28.495 / 19.491 / 17.670 |
| silence.aac | — | — | 10.187 / 6.489 / 13.992 | 40.639 / 6.867 / 14.592 |

## First-call profile

The [stage measurements](phases.csv) use three fresh processes per case with separate runs for the session API, the lower-level container and decoder API, and the comparison demuxer. The table shows the updated Mediana with tiered compilation enabled. The five stages refer to the lower-level API, in milliseconds. The last two columns use the session API, summing stage medians from `OpenAudioAsync` through disposal.

| Input | Container | Decoder setup | First packet | Decode | Disposal | Session total | JIT time during session |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| LC speech | 15.04 | 2.97 | 1.77 | 29.30 | 1.24 | 56.42 | 51.43 |
| HE stereo | 15.12 | 2.72 | 1.81 | 45.37 | 0.86 | 72.71 | 67.43 |
| HE parametric stereo | 15.28 | 2.77 | 1.81 | 59.82 | 0.91 | 87.71 | 82.13 |
| LC stereo M4A | 36.44 | 3.09 | 2.37 | 32.90 | 0.88 | 95.11 | 88.99 |

`JitInfo.GetCompilationTime` and `GetCompiledMethodCount` are process counters sampled at API boundaries. Background compilation can overlap the call. These diagnostics are separate from the timed runs. For example, opening the M4A container alone compiled 387 methods and took 36.44 ms, of which compilation accounted for approximately 33.49 ms. The full Mediana session compiled 681 methods on that input, compared with 389 for the ManagedCodecs demuxer and decoder. The two APIs perform different setup work.

## Fidelity and frame timing

The [21-file verification](validation.csv) covers 9,976 frames and 26,431,488 float samples across all channels. For every frame, the sample count up to that point divided by the sample rate equals its timestamp in rational seconds. All counts, timestamps and sample values match the baseline. Skipping the inverse transform on silent bands changes the sign of some floating-point zeros in `pauses.aac` and `silence.aac`. The other 19 PCM streams are byte-identical. Output from the updated x64 JIT, JIT without AVX, JIT without hardware intrinsics and a standalone Linux x64 Native AOT build agrees byte for byte on all 21 files.

The [previous reference checks](../2026-12-19-he-aac/README.md#output-verification) cover 17 of the files. The input, PCM and timestamp SHA-256 digests match that run. For the four additional files, compare the complete interleaved float32 signal against FFmpeg 6.1.1. Use `-ignore_editlist 1` on the M4A files to retain all coded samples. Both decoders reproduce digital silence exactly. On the two M4A inputs and the speech with pauses, the signal-to-error ratio exceeds 138 dB for Mediana and 135 dB for ManagedCodecs. Both decoders return equal frame counts, sample counts, sample rates and channel counts on the 12 timed inputs. The six-patch stream and the changing-parameter control remain outside the timings.

## Reproduction

Use the [17 reference files](../2026-12-19-he-aac/README.md#reproduction) and the two recordings `lc-mono-48.m4a` and `lc-stereo-44.m4a` [in the test data](../../../../tests/Mediana.Tests/Data/Aac/). From the repository root generate the two additional controls with FFmpeg 6.1.1.

```sh
ffmpeg -v error -nostdin -f lavfi -i anullsrc=r=48000:cl=stereo -t 30 \
  -c:a aac -b:a 128k -f adts silence.aac
ffmpeg -v error -nostdin -stream_loop -1 -i tests/Mediana.Tests/Data/Flac/mono-speech.flac \
  -t 30 -af "volume='if(lt(mod(t,4),2),1,0)':eval=frame" \
  -ar 48000 -ac 1 -c:a aac -aac_pns 0 -b:a 96k -f adts pauses.aac
```

Build in Release on Linux x64 with SDK 11.0.101, .NET 11.0.1, runtime async and ManagedCodecs.Aac and ManagedCodecs.Containers 0.19.0. The host used an Intel Core i5-12450H. Pin each process to logical CPUs 2 and 4 and set `DOTNET_PROCESSOR_COUNT=2`. For JIT runs set `DOTNET_TieredCompilation` from the `tiered` column. For Native AOT publish the same comparison executable with `-r linux-x64 -p:PublishAot=true` for each version. Measure the peer in the executable containing the updated Mediana. Keep the standalone Native AOT validation build free of peer dependencies.

Follow the [file session procedure](../2026-12-15-aac-files/README.md#reproduction). Preload the bytes and register both container readers and the AAC decoder before timing. Measure from session creation to disposal. Use a new session for each pass. Read through `OpenAudioAsync` and `ReadFrameAsync` in Mediana and the matching demuxer and `AacDecoder` in ManagedCodecs. Consume the first sample of each frame in the library's native layout. Perform output conversion and validation separately.

For each of five rounds, shuffle the workloads and run the three builds in shuffled order for each workload. Each observation uses a fresh process. The `first` operation reads one frame, and `cold` decodes to EOF, both without warmup. For `warm`, decode the complete input for one untimed batch, collect garbage and take the median of five timed batches. Divide each batch by its repetition count. Tables use the median across processes for each metric. Wall and CPU times are in microseconds in the CSV. Managed allocations are bytes per pass. Peak working set is for the entire process, including the input and runtime.
