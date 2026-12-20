# AAC decoding with portable SIMD

[570 observations](runs.csv) · [Medians and ranges](measurements.csv) · [Paired ratios](paired.csv) · [Single-core check](confirm.csv) · [Vector dispatch](dispatch.csv)

Mediana `63926fe0` runs the same AAC sessions as Mediana `0cf5a889` and ManagedCodecs 0.19.0. The 15 complete inputs contain 9,316 frames and 23,819,264 float samples. The four first-frame cases cover AAC-LC speech, stereo M4A, HE-AAC stereo and HE-AAC with parametric stereo.

## Results

With the default Native AOT build the updated decoder took 16.4% less time and 16.7% less CPU on complete files than the baseline. Managed allocations were unchanged. Warm JIT time and CPU changed by less than 1% in aggregate. The first tiered JIT call took 4.7% longer in this run.

Compared with ManagedCodecs, Mediana led in 12 of 15 warm JIT cases. In Native AOT it reached the first frame sooner in all 20 pairs but required 12.3% more elapsed time on complete inputs. Warm managed allocations were 3.9% of the peer's with JIT and 4.3% with AOT. Peak working set was 12.4% and 28.0% lower respectively.

Each ratio divides updated Mediana by the reference in the same round. Take the median across the five rounds for each input, then the median across inputs. Lower is better. The last two columns count inputs with a median time ratio below one and individual pairs with lower elapsed time.

| Operation | Reference | Elapsed | CPU | Allocated | Peak RSS | Faster inputs | Faster pairs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Warm file, AOT | Mediana before | 0.836 | 0.833 | 1.000 | 1.001 | 13/15 | 63/75 |
| Warm file, AOT | ManagedCodecs | 1.123 | 1.145 | 0.043 | 0.720 | 4/15 | 24/75 |
| Warm file, JIT | Mediana before | 0.997 | 1.006 | 1.000 | 1.000 | 8/15 | 34/75 |
| Warm file, JIT | ManagedCodecs | 0.945 | 0.945 | 0.039 | 0.876 | 12/15 | 51/75 |
| First frame, AOT | Mediana before | 0.972 | 0.971 | 1.000 | 1.000 | 3/4 | 13/20 |
| First frame, AOT | ManagedCodecs | 0.558 | 0.564 | 0.367 | 0.953 | 4/4 | 20/20 |
| First frame, JIT | Mediana before | 1.047 | 1.053 | 1.000 | 0.997 | 1/4 | 7/20 |
| First frame, JIT | ManagedCodecs | 1.207 | 1.222 | 0.445 | 0.944 | 2/4 | 7/20 |

## Selected full decodes

Each cell gives the median for earlier Mediana / updated Mediana / ManagedCodecs. The ratio of two independent medians can differ from the paired result above.

| Runtime | Input | Elapsed ms | CPU ms | Allocated bytes | Peak MiB |
| --- | --- | ---: | ---: | ---: | ---: |
| AOT | lc-speech.aac | 23.22 / 19.42 / 12.80 | 23.23 / 19.25 / 12.79 | 783,712 / 783,712 / 5,787,512 | 18.8 / 18.8 / 24.3 |
| AOT | music-stereo.aac | 160.21 / 85.30 / 88.23 | 148.75 / 85.26 / 84.91 | 624,112 / 624,112 / 15,400,536 | 18.2 / 18.3 / 23.4 |
| AOT | music-ps.aac | 165.75 / 146.86 / 112.41 | 165.76 / 145.32 / 112.41 | 562,944 / 562,944 / 14,832,752 | 17.8 / 17.8 / 22.9 |
| AOT | sbr-stereo.aac | 1.96 / 2.58 / 1.31 | 1.96 / 2.57 / 1.32 | 29,192 / 29,192 / 619,040 | 16.0 / 16.0 / 23.2 |
| JIT | lc-speech.aac | 11.62 / 9.82 / 10.68 | 11.64 / 9.82 / 10.69 | 783,720 / 783,720 / 5,787,512 | 49.6 / 49.5 / 54.2 |
| JIT | music-stereo.aac | 78.52 / 61.22 / 81.18 | 65.16 / 61.22 / 78.39 | 541,080 / 541,080 / 15,400,344 | 49.3 / 49.2 / 55.3 |
| JIT | music-ps.aac | 60.58 / 63.77 / 63.11 | 60.58 / 63.78 / 63.10 | 522,104 / 522,104 / 14,832,568 | 49.0 / 49.0 / 55.0 |
| JIT | sbr-stereo.aac | 1.00 / 1.11 / 1.18 | 1.00 / 1.11 / 1.18 | 27,568 / 27,568 / 618,848 | 47.4 / 47.4 / 55.1 |

## Single-core check

The host ran other jobs. First-frame JIT times for updated Mediana on `lc-speech.aac` ranged from 54.46 to 178.66 ms. Round four resumed after an interruption by repeating the unfinished three-reader group in its original order.

A [separate check](confirm.csv) pinned each process to logical CPU 8 with `DOTNET_PROCESSOR_COUNT=1` and used all six orders of the three readers once per workload. It kept the same batch sizes, tiering and warmup. These 144 observations are excluded from the main tables.

- In AOT the updated decoder took less time than the baseline in all 24 warm pairs. Median paired savings were 9.1% on LC speech, 19.2% on stereo music, 13.7% on music with parametric stereo and 11.7% on short stereo SBR. The apparent slowdown on short SBR in the main run did not recur. ManagedCodecs still led in all 24 pairs.
- In warm JIT the change in elapsed time was under 0.2% on speech and music with parametric stereo. Stereo music took 2.1% longer in the updated build by paired median and lost all six pairs against the baseline. ManagedCodecs led in 17 of the 18 comparisons against updated Mediana.
- First-frame JIT time for LC speech was 1.1% higher than the baseline and 45.9% higher than ManagedCodecs. The ranking depends on the processor, input and whether the session includes first-call compilation.

## Why vector width matters

The [dispatch experiment](dispatch.csv) used the baseline decoder in three shuffled rounds, separately from the main comparison. It measured CPU milliseconds per complete warm decode. The JIT control disabled AVX with `DOTNET_EnableAVX=0`. A separate Native AOT control targeted AVX2 with `-p:IlcInstructionSet=avx2`.

| Input | JIT | JIT without AVX | Default AOT | AOT targeting AVX2 |
| --- | ---: | ---: | ---: | ---: |
| lc-speech.aac | 9.17 | 13.97 | 13.60 | 9.04 |
| music-stereo.aac | 46.48 | 94.45 | 95.77 | 45.33 |
| music-ps.aac | 52.95 | 100.61 | 100.29 | 51.98 |

On this x64 host, disabling AVX in the JIT reproduced much of the AOT cost. The old decoder required AVX or AVX2 to use several paired transforms. The updated decoder also processes pairs using two 128-bit vectors. The Fourier transform, inverse MDCT, quadrature mirror filters, high-band prediction and parametric stereo share complex arithmetic. AVX and AVX2 still accelerate the relevant operations when available. Scalar execution remains available. All main AOT results use the default instruction set.

## Fidelity

The 21 [input and output fingerprints](../2026-12-19-aac-startup/validation.csv) cover 9,976 frames and 26,431,488 float samples across all channels. Mediana reproduced every PCM byte and frame timestamp from the baseline on x64. The six configurations were optimized JIT, JIT without AVX2, JIT without AVX, JIT without hardware intrinsics, default Native AOT and a standalone Native AOT executable without ManagedCodecs. The [earlier FFmpeg checks](../2026-12-19-aac-startup/README.md#fidelity-and-frame-timing) apply to these unchanged waveforms.

The [ManagedCodecs output](peer.csv) also matched between JIT and AOT on all 15 timed inputs. Both libraries agreed on frame counts, sample counts, rates and channel counts. Each library has its own waveform and clock fingerprints. Mediana records rational frame timestamps and ManagedCodecs records demuxer packet timestamps. The clock hashes are comparable within a library only. The six-patch and changing-parameter controls remain outside the comparison.

## Reproduction

Use the [input preparation and session procedure](../2026-12-19-aac-startup/README.md#reproduction) with the files listed in [runs.csv](runs.csv). Build Release for Linux x64 with SDK 11.0.101, .NET 11.0.1, runtime async and ManagedCodecs.Aac and ManagedCodecs.Containers 0.19.0. Publish each comparison executable with `-r linux-x64 -p:PublishAot=true`. Measure ManagedCodecs in the executable containing updated Mediana. Pin each process to logical CPUs 2 and 4 on the Intel Core i5-12450H and set `DOTNET_PROCESSOR_COUNT=2`.

Preload each input into a seekable stream and register the readers and decoder before the timer starts. Measure from session creation through disposal. Mediana uses `OpenAudioAsync` and `ReadFrameAsync`. ManagedCodecs uses `AdtsDemuxer` or `Mp4Demuxer` with `AacDecoder`. Consume the first sample of each frame in the native layout. Convert and hash complete output separately.

Run all three readers in shuffled order on each workload in each of five shuffled rounds. Start a new process for each observation. The first-frame operation uses a single pass without warmup and enables JIT tiering. Warm runs disable tiering, decode an untimed batch, collect garbage and take the median of five timed batches. Each pass opens a new session and reads to EOF. Divide by ten passes per batch for `ps.aac`, `sbr-stereo.aac` and `lc-stereo-44.m4a`. Other batches contain one pass. Record elapsed and process CPU time in microseconds, managed bytes allocated per pass and process peak working set in MiB, including setup and warmup for the latter.
