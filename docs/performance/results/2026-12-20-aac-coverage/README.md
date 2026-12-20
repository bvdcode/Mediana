# AAC decoding across FATE and FFmpeg Samples

[Input inventory](corpus.csv) · [Waveform comparisons](scores.csv) · [Seek results](seek.csv) · [Regression controls](verified.csv) · [Timings](measurements.csv) · [Individual runs](runs.csv)

Mediana `a02ec634` completed 51 of 64 distinct recordings. All 48 that ManagedCodecs 0.19.0 decoded are among those 51. The [previous comparison](../2026-12-20-aac-simd/README.md#aac-file-coverage) had four cases that only ManagedCodecs completed. The new run uses `6a6c1a48` as the baseline.

## Input coverage

The two suites contained 86 regular files with an `.aac` or `.m4a` suffix. FFprobe identified 77 AAC inputs, seven ALAC inputs and two unknowns. FFmpeg 6.1.1 completed 70 of the AAC inputs with `-xerror`. Grouping those 70 by SHA-256 leaves 64 distinct inputs. All duplicate observations agreed within each reader.

| Decoder | Completed files / 70 | Distinct completed / 64 | Distinct matching sample count, rate and channel count / 64 |
| --- | ---: | ---: | ---: |
| Mediana before | 53 | 47 | 45 |
| Mediana current | 57 | 51 | 49 |
| ManagedCodecs | 52 | 48 | 46 |

Both managed decoders returned mono for FATE's `tones_afconvert_16000_mono_aac_he.m4a` and `tones_afconvert_44100_mono_aac_he.m4a`. FFmpeg emitted stereo with two identical channels on each file. The waveform comparison uses one reference channel for these two cases. They remain outside the matching-format counts. The thirteen inputs that neither managed reader completed include multiple MP4 sample descriptions, ADTS framing errors and unsupported AAC configurations or payloads.

## Four additional files

| SHA-256 prefix | Input | Frames | Samples per channel | Rate, Hz | Mediana SNR, dB | ManagedCodecs SNR, dB |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 37b28c | FATE stereo HE-AAC v2, 16 kHz source | 34 | 69,632 | 32,000 | 114.98 | 25.11 |
| b08cde | FATE stereo HE-AAC v2, 44.1 kHz source | 46 | 94,208 | 44,100 | 120.89 | 26.89 |
| 79faa4 | FFmpeg Samples `aactestfile.aac` | 293 | 300,032 | 16,000 | 138.57 | 135.86 |
| b45944 | FFmpeg Samples `aac-channel-conf.aac` | 3,039 | 3,111,936 | 22,050 | 138.34 | 135.84 |

- The two [HE-AAC](../../../he-aac-decoding.md) recordings begin before the first SBR header. Compatible decoding carries the upsampled core history into the first signaled frequency tables. The first transmitted stereo envelope ramps up from zero. For comparison, FFmpeg 6.1.1 implements [SBR startup](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/aacsbr_template.c#L1158-L1167) and [stereo mixing history](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/aacps.c#L580-L592).
- The [ADTS reader](../../../adts-reading.md) recognizes a 140-byte APEv2 trailer containing ReplayGain text at the end of `aactestfile.aac`. It checks the declared extent and matching header and footer. Binary items are skipped in bounded chunks. See the [APEv2 layout](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavformat/apetag.c#L175-L225) and [key and value definitions](https://github.com/quodlibet/mutagen/blob/master/mutagen/apev2.py#L43-L62).
- `aac-channel-conf.aac` has redundant zero padding after completed AAC blocks. Compatible mode accepts zeros at a known boundary, after block and protection checks. Strict mode still rejects them. Nonzero trailing data fails in either mode.

The six inputs in [scores.csv](scores.csv) gave identical Mediana PCM and timestamps in Release JIT, Native AOT with the reference packages and a separate Native AOT build with only Mediana. Forward and indexed reads agreed on both ADTS inputs. Compare interleaved float samples without delay fitting, rescaling or clipping. SNR is 10 log₁₀ of reference energy divided by squared error summed over all samples.

For each input, seek in one session to zero-based frames 0, 1, floor(frame count / 4), the penultimate frame and 1 again. All 30 returned times and frame lengths matched continuous decoding. All three builds agreed. PCM matched continuous decoding exactly at 24 positions. The six other HE-AAC positions had 72.74–85.47 dB SNR and maximum absolute error 0.000269. A bounded restart does not reproduce all prior synthesis history.

All 24 [earlier controls](../2026-12-20-aac-simd/validation.csv) retained their timestamps. PCM stayed identical on 22. The changing-parameter PS control improved from 103.88 to 112.93 dB against its mathematical reference. The 36 kbit/s HE-AAC v2 recording improved from 125.01 to 125.41 dB against FFmpeg.

## Warm Native AOT performance

Each cell shows Mediana / ManagedCodecs. CPU time covers the process. Memory columns cover complete decoding.

| Input | First frame, µs | Full elapsed, ms | Full CPU, ms | Managed KiB per decode | Peak RSS, MiB |
| --- | ---: | ---: | ---: | ---: | ---: |
| 37b28c | 35.97 / 141.07 | 3.03 / 3.24 | 3.03 / 3.24 | 51.09 / 957.09 | 16.19 / 23.53 |
| b08cde | 37.27 / 135.07 | 3.92 / 4.35 | 3.92 / 4.35 | 58.38 / 1157.34 | 16.16 / 23.47 |
| 79faa4 | 25.01 / 19.73 | 4.63 / 4.50 | 4.60 / 4.50 | 179.41 / 2761.30 | 19.47 / 22.32 |
| b45944 | 176.07 / 84.71 | 46.02 / 45.29 | 46.03 / 45.29 | 1753.91 / 27468.45 | 22.92 / 23.66 |
| lc-speech | 77.40 / 32.72 | 9.87 / 9.32 | 9.87 / 9.32 | 765.36 / 5651.87 | 22.65 / 22.50 |
| sbr-stereo | 63.21 / 113.59 | 1.12 / 1.26 | 1.12 / 1.26 | 28.53 / 604.53 | 16.32 / 23.30 |
| 36kbps_st_48kHz_eaac+_adts | 103.04 / 156.39 | 24.53 / 26.55 | 24.53 / 26.55 | 200.64 / 5243.16 | 15.71 / 23.64 |

Mediana finished the two additional M4A files 6.7% and 9.8% sooner. The two additional ADTS files took 2.9% and 1.6% longer. Their indexed readers also took longer to deliver the first frame. On those four full files Mediana used 5.0–6.5% of the managed allocation volume. Process peaks include setup and retained memory.

The baseline could not complete the four new files. On the three existing controls, full decode elapsed time changed by +0.3% for LC speech, −0.8% for SBR stereo and +1.3% for 36 kbit/s HE-AAC v2. Allocations rose by 8–16 bytes per session. LC speech still took 5.9% longer than ManagedCodecs.

## Reproduction

Use the [AAC setup](../2026-12-20-aac-simd/README.md#reproduction) and resolve input bytes by SHA-256. For the inventory select audio stream zero. Use FFmpeg 6.1.1 with `-xerror -flags2 +skip_manual -threads 1` and, for M4A, `-ignore_editlist 1`. Map `0:a:0` to `-c:a pcm_f32le -f framecrc` for counts and `-f f32le` for samples. The inventory records the last output rate and channel count, and sums samples per channel across frames. The columns `before`, `current` and `peer` follow the coverage table. Run each inventory case once in a separate Native AOT process.

Use .NET SDK 11.0.101, runtime 11.0.1, Linux x64 Release and the default Native AOT instruction set. For the standalone check enable reference AOT compatibility validation and treat compiler and native compiler warnings as errors. For timing pin each process to logical CPU 2 on the same shared Intel Core i5-12450H with `DOTNET_PROCESSOR_COUNT=1`. Follow [runs.csv](runs.csv) for shuffled order and repetitions. Preload input into a seekable memory stream. Register ADTS, MP4 and AAC once. For every timed operation open a new audio session, read the first sample from each returned frame through the first frame or EOF, then dispose. ManagedCodecs uses its extension-selected ADTS or MP4 demuxer and AAC decoder. Check complete PCM separately from timing.

For each of five rounds, run one process per input, operation and engine. Warm up for up to ten sessions, collect garbage, then record the median of five batches per process. Divide elapsed time, CPU time and managed allocated bytes by repetitions. Measure peak working set over the whole process. [Measurements](measurements.csv) reports medians across rounds and the range of elapsed times. First-frame timing includes session opening with a warm runtime and excludes process startup.
