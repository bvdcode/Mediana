# HE-AAC synthesis and stereo startup

[Medians](measurements.csv) · [All 330 runs](runs.csv) · [PCM and timestamp verification](validation.csv) · [Six-patch input](fate.csv)

## Complete warm decode

The timing comparison covers 13 HE-AAC inputs, from short transients to 45 seconds of speech. The three controls below the main table and a stream rejected by both comparison builds are outside this group. Each number triple is **Mediana 9510cf98 / Mediana 8f0e1e2b / ManagedCodecs 0.19.0**. Timings include opening the input, decoding until EOF and releasing the session.

Elapsed and CPU time fell by 13–21% against the Mediana baseline. Elapsed time improved in all 65 paired rounds. Compared with ManagedCodecs, the median of the 13 per-input elapsed time ratios was 0.941. Mediana recorded lower median elapsed and CPU times on 11 inputs. Eight of those led in every round. On `ps.aac` and `WishI-48kSBRPS.aac` Mediana took 1.3% and 1.4% longer, respectively. Small differences can change sign from round to round.

Peak working set was 47.15–50.27 MiB for Mediana and 54.27–56.07 MiB for ManagedCodecs. Mediana allocated 3.7–8.2% as many managed bytes as the peer per pass. Allocations grew by at most 0.15% against the Mediana baseline.

| Input | Wall ms | CPU ms | Peak MiB | Allocated KiB |
| --- | ---: | ---: | ---: | ---: |
| 36kbps_st_48kHz_eaac+_adts.aac | 22.55 / 18.41 / 19.01 | 22.55 / 18.42 / 19.02 | 47.42 / 47.39 / 55.72 | 198.17 / 198.20 / 5242.98 |
| 48kbps_st_44kHz_aac+_adts.aac | 19.10 / 15.83 / 16.82 | 19.10 / 15.83 / 16.82 | 47.20 / 47.30 / 55.65 | 206.93 / 206.96 / 5188.41 |
| WishI-48kSBR.aac | 24.46 / 19.92 / 21.00 | 24.46 / 19.93 / 21.00 | 47.58 / 47.36 / 55.62 | 246.49 / 246.52 / 6431.84 |
| WishI-48kSBRPS.aac | 28.68 / 23.73 / 23.41 | 28.68 / 23.73 / 23.41 | 47.67 / 47.55 / 55.70 | 241.17 / 241.20 / 6513.56 |
| attack-ps.aac | 40.00 / 31.69 / 34.73 | 40.00 / 31.69 / 34.73 | 48.35 / 48.30 / 56.07 | 346.96 / 346.98 / 9051.22 |
| attacks-stereo.aac | 27.04 / 23.28 / 23.53 | 27.05 / 23.29 / 23.53 | 47.77 / 47.83 / 55.71 | 273.42 / 273.45 / 6732.46 |
| music-ps.aac | 62.18 / 50.04 / 53.88 | 62.19 / 50.04 / 53.88 | 49.49 / 49.52 / 55.07 | 542.95 / 542.98 / 14484.93 |
| music-stereo.aac | 56.97 / 44.86 / 49.73 | 56.98 / 44.86 / 49.73 | 49.59 / 49.64 / 55.38 | 562.09 / 562.12 / 15039.40 |
| ps.aac | 4.10 / 3.41 / 3.37 | 4.10 / 3.41 / 3.37 | 49.27 / 48.95 / 55.15 | 50.34 / 50.36 / 1231.91 |
| sbr-mono.aac | 0.55 / 0.45 / 0.52 | 0.55 / 0.45 / 0.52 | 47.02 / 47.15 / 54.27 | 21.45 / 21.48 / 311.43 |
| sbr-stereo.aac | 1.03 / 0.90 / 0.99 | 1.03 / 0.90 / 0.99 | 47.51 / 47.64 / 55.10 | 27.48 / 27.52 / 604.34 |
| speech-mono.aac | 36.00 / 29.57 / 32.39 | 36.00 / 29.57 / 32.40 | 50.58 / 50.27 / 55.55 | 754.66 / 754.69 / 9291.88 |
| tonal.aac | 2.00 / 1.67 / 1.68 | 2.00 / 1.67 / 1.68 | 48.03 / 47.95 / 55.90 | 32.81 / 32.84 / 832.61 |

### Control inputs

| Input | Wall ms | CPU ms | Peak MiB | Allocated KiB |
| --- | ---: | ---: | ---: | ---: |
| lc-attacks.aac | 9.30 / 9.61 / 10.12 | 9.30 / 9.62 / 10.13 | 47.88 / 47.66 / 54.30 | 436.70 / 436.73 / 6059.26 |
| lc-speech.aac | 8.69 / 8.60 / 8.50 | 8.71 / 8.61 / 8.48 | 50.00 / 49.91 / 54.32 | 811.12 / 811.16 / 5651.87 |
| parameters.aac | 4.50 / 3.86 / 3.75 | 4.50 / 3.86 / 3.75 | 49.38 / 49.15 / 55.05 | 51.98 / 52.00 / 1234.38 |

## Cold first frame

Mediana took 5–21% longer than ManagedCodecs on all five HE-AAC cold starts. Against the previous Mediana, the median change across the five files was a 2.9% increase. The separate AAC-LC speech control took 123.46 ms against 69.93 ms for ManagedCodecs.

| Input | Wall ms | CPU ms | Peak MiB | Allocated KiB |
| --- | ---: | ---: | ---: | ---: |
| lc-speech.aac | 119.53 / 123.46 / 69.93 | 107.24 / 113.06 / 69.96 | 44.71 / 44.77 / 44.22 | 451.63 / 451.66 / 848.38 |
| music-ps.aac | 181.65 / 189.56 / 175.60 | 168.65 / 175.63 / 175.62 | 45.36 / 45.21 / 45.00 | 420.67 / 416.80 / 948.81 |
| music-stereo.aac | 159.04 / 163.63 / 135.26 | 149.02 / 149.18 / 135.29 | 44.98 / 45.03 / 44.80 | 535.13 / 531.27 / 801.67 |
| ps.aac | 179.98 / 187.08 / 178.22 | 166.27 / 173.69 / 178.26 | 45.00 / 45.14 / 44.79 | 390.58 / 386.70 / 918.72 |
| sbr-stereo.aac | 167.64 / 167.04 / 139.99 | 152.02 / 156.65 / 140.00 | 44.70 / 44.70 / 44.48 | 503.49 / 499.62 / 775.78 |
| speech-mono.aac | 153.27 / 152.58 / 137.83 | 143.69 / 144.85 / 137.88 | 44.86 / 44.94 / 44.50 | 375.91 / 372.04 / 670.02 |

## Output verification

On the 16 common ADTS inputs, both readers produced 6,955 frames and 21,359,616 float samples across all channels. Both Mediana versions emitted the same frame timestamps and sample counts. Each timestamp was checked against the cumulative sample count using rational arithmetic. Output from the new x64 JIT build matched builds running with AVX disabled, all hardware intrinsics disabled and Linux x64 Native AOT byte for byte. These checks include the separate 169-frame test below. The AOT build contains only the Mediana path.

The half-length synthesis FFT combines the even and reversed odd subbands. A direct summation test covers both synthesis rates. Before the stereo correction, the three optimizations together changed one float sample on the 16 inputs, in a 45-second speech recording. The absolute change was 5.82 × 10⁻¹¹. The other 15 streams were bit-exact.

Two recordings exposed problems with the first second of HE-AAC v2 audio.

- On `WishI-48kSBRPS.aac`, a PS header with no initial parameters precedes differential updates. The old decoder held the neutral mix until frame 23. Applying the updates in sequence raised the full-file signal-to-error ratio against FFmpeg from 20.37 to 128.08 dB. The random-access inspector still requires independent parameters for a restart away from the origin.
- On [sbr_i-ps_i.aac](fate.csv), both the baseline and ManagedCodecs rejected a six-patch SBR layout. Compatible mode reconstructs all six patches with an optional warning. Strict mode rejects the layout. With just the layout change the signal-to-error ratio was 24.76 dB. With the stereo correction it reached 92.11 dB on 346,112 samples per channel at 44.1 kHz. Neither rejected decode enters the timing comparison.

The reference is FFmpeg 6.1.1 float32 PCM, with no delay adjustment or trimming. For a mono result, compare the first reference channel. The [changing-parameter control](../../../../tests/Mediana.Tests/Data/AacPs/README.md) uses the separate mathematical reference supplied with the test. ManagedCodecs scored 14.17 dB on this control. Its timing is listed separately from the comparable HE-AAC results. The signal-to-error ratio measures waveform agreement with the selected decoder or mathematical control. It does not predict perceived quality.

## Reproduction

Use the [previous 12 inputs and preparation commands](../2026-12-15-he-aac/README.md#reproduction), the four ADTS streams in [FFmpeg Samples](https://samples.ffmpeg.org/A-codecs/suite/AAC+/), and the [Coding Technologies check stream](https://fate-suite.ffmpeg.org/aac/CT_DecoderCheck/sbr_i-ps_i.aac). Match SHA-256 hashes in [validation.csv](validation.csv) and [fate.csv](fate.csv).

Run Release on Linux x64 with SDK 11.0.101, .NET 11.0.1 and runtime async. The test host used an Intel Core i5-12450H. Pin each process to logical CPUs 2 and 4, setting `DOTNET_PROCESSOR_COUNT=2` and `DOTNET_TieredCompilation=0`. Follow the [ADTS session procedure](../2026-12-15-aac-files/README.md#reproduction) with ManagedCodecs.Aac and ManagedCodecs.Containers 0.19.0. Open a new session from the same preloaded input stream on every pass. Consume the first sample of every frame in each library's native layout. Interleave the peer output only for validation outside the timed runs.

Shuffle the 66 combinations for each of five rounds. In each warm process, run one untimed batch, collect garbage and measure five batches using the repetition counts in the CSV. Report medians per pass in each process and then across processes. Each cold process measures session creation through disposal after one frame, with no warmup. Process launch, input loading and engine registration are outside the timer. Peak working set includes the input and runtime. CPU and elapsed time in the CSV are in microseconds. Allocations are total managed bytes per pass. Packet bytes are unused in decode runs.
