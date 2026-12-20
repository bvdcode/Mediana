# AAC spectral decoding and SIMD transforms

[1,560 runs](runs.csv) · [Per-input medians and ranges](measurements.csv) · [Paired ratios](paired.csv) · [Output checks](validation.csv)

On 22 full files Mediana `45b4f31b` took 2.2–15.1% less elapsed time than `f9d0ae21` in the four combinations of processor core and runtime. Median managed allocations were unchanged. The largest reduction was on the efficiency core with Native AOT, where 21 of 22 inputs improved and CPU time fell 14.9%.

## Full files

The 22 timed files contain 11,971 frames and 30,066,688 float samples across channels. Compared with ManagedCodecs 0.19.0, Mediana used 5.1–5.2% of the managed allocation volume and 69–88% of the peak working set. On the efficiency core with JIT the overall elapsed advantage was small at 2.3%, with 13 of 22 inputs finishing sooner.

P and E refer to performance and efficiency cores. Each ratio divides a Mediana observation by its reference in the same round. Take the median of five ratios per input, then the median over equally weighted inputs. Smaller is better. The final columns count inputs with a median elapsed ratio below one and individual pairs with a lower elapsed time.

| Core | Runtime | Reference | Elapsed | CPU time | Allocated | Peak RSS | Faster inputs | Faster pairs |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| P | JIT | Mediana before | 0.978 | 0.979 | 1.000 | 1.001 | 16/22 | 65/110 |
| P | JIT | ManagedCodecs | 0.862 | 0.882 | 0.051 | 0.873 | 19/22 | 90/110 |
| P | AOT | Mediana before | 0.954 | 0.953 | 1.000 | 1.000 | 17/22 | 75/110 |
| P | AOT | ManagedCodecs | 0.935 | 0.931 | 0.052 | 0.692 | 18/22 | 82/110 |
| E | JIT | Mediana before | 0.962 | 0.967 | 1.000 | 1.000 | 19/22 | 80/110 |
| E | JIT | ManagedCodecs | 0.977 | 0.987 | 0.051 | 0.875 | 13/22 | 64/110 |
| E | AOT | Mediana before | 0.849 | 0.851 | 1.000 | 0.998 | 21/22 | 100/110 |
| E | AOT | ManagedCodecs | 0.946 | 0.930 | 0.052 | 0.704 | 18/22 | 78/110 |

Restricting the same five rounds to the [previous 19 files](../2026-12-19-aac-filterbank/README.md) gives elapsed ratios against ManagedCodecs of 0.886 (JIT) and 0.937 (AOT) on P, and 0.999 (JIT) and 0.912 (AOT) on E. The JIT result on E is effectively tied on that subset.

### Profiles

Nine AAC-LC files produce 1,024 samples per channel per frame and thirteen HE-AAC files produce 2,048. The HE-AAC group on E with JIT took 0.5% longer than the peer. On the mono speech input `lc-speech.aac`, the updated Native AOT decoder on E reduced elapsed time by 19.4% against the baseline and still took 9.4% longer than ManagedCodecs.

| Core | Runtime | AAC-LC vs before | AAC-LC vs peer | HE-AAC vs before | HE-AAC vs peer |
| --- | --- | ---: | ---: | ---: | ---: |
| P | JIT | 0.952 | 0.749 | 0.999 | 0.906 |
| P | AOT | 0.882 | 0.891 | 0.964 | 0.946 |
| E | JIT | 0.955 | 0.972 | 0.967 | 1.005 |
| E | AOT | 0.829 | 0.952 | 0.883 | 0.945 |

### Selected full files on the efficiency core

Cells show independent medians for earlier Mediana / updated Mediana / ManagedCodecs. Ratios of these medians can differ from the median of paired ratios above.

| Runtime | Input | Elapsed ms | CPU ms | Allocated bytes | Peak MiB |
| --- | --- | ---: | ---: | ---: | ---: |
| JIT | lc-speech.aac | 19.39 / 18.50 / 17.28 | 19.40 / 18.35 / 16.90 | 783,720 / 783,720 / 5,787,512 | 49.7 / 49.7 / 54.0 |
| JIT | music-stereo.aac | 111.81 / 114.73 / 113.19 | 109.94 / 108.50 / 112.66 | 541,080 / 541,080 / 15,400,344 | 49.1 / 49.3 / 55.3 |
| JIT | music-ps.aac | 128.04 / 123.18 / 131.71 | 127.03 / 122.95 / 130.12 | 522,104 / 522,104 / 14,832,568 | 49.0 / 49.0 / 55.1 |
| AOT | lc-speech.aac | 24.27 / 19.46 / 17.68 | 23.94 / 19.22 / 17.62 | 783,712 / 783,712 / 5,787,512 | 18.9 / 18.9 / 24.5 |
| AOT | music-stereo.aac | 132.36 / 115.39 / 110.31 | 131.35 / 114.99 / 110.30 | 624,112 / 624,112 / 15,400,536 | 18.2 / 18.2 / 23.3 |
| AOT | music-ps.aac | 132.95 / 136.37 / 135.71 | 132.96 / 136.36 / 135.72 | 562,944 / 562,944 / 14,832,752 | 17.8 / 17.8 / 22.8 |

## First output

The first call with JIT took 33.4% longer than ManagedCodecs on P and 29.1% longer on E. Native AOT delivered the first frame sooner on all 40 pairs against ManagedCodecs. The four cases are mono speech, stereo M4A, HE-AAC stereo and parametric stereo.

| Core | Runtime | Reference | Elapsed | CPU time | Allocated | Peak RSS | Faster inputs | Faster pairs |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| P | JIT | Mediana before | 1.032 | 1.036 | 1.000 | 1.000 | 1/4 | 5/20 |
| P | JIT | ManagedCodecs | 1.334 | 1.251 | 0.441 | 0.948 | 1/4 | 5/20 |
| P | AOT | Mediana before | 0.991 | 0.990 | 1.000 | 1.003 | 3/4 | 10/20 |
| P | AOT | ManagedCodecs | 0.520 | 0.517 | 0.366 | 0.956 | 4/4 | 20/20 |
| E | JIT | Mediana before | 0.966 | 0.977 | 0.992 | 1.000 | 4/4 | 15/20 |
| E | JIT | ManagedCodecs | 1.291 | 1.284 | 0.437 | 0.943 | 2/4 | 8/20 |
| E | AOT | Mediana before | 0.985 | 0.980 | 1.000 | 0.997 | 2/4 | 12/20 |
| E | AOT | ManagedCodecs | 0.441 | 0.435 | 0.366 | 0.951 | 4/4 | 20/20 |

## Decoder changes and waveform checks

The AAC decoder reuses a 64-bit window for consecutive spectral Huffman symbols, including sign bits. Escape codes switch back to the checked bit reader. The transform and filter bank keep pairs of real and imaginary components in SIMD registers when the instruction set permits. The spectral tests exercise every supported codebook at all eight bit alignments and enforce the declared end of a bitstream even when more bytes are present in memory.

[Waveforms and timestamps](validation.csv) cover 24 inputs. The output of Mediana is byte-identical to the earlier revision for both float32 PCM and frame timestamps. Each timestamp also equals cumulative samples per channel divided by sample rate. The seven x64 configurations are default JIT, four JIT runs disabling AVX2, AVX, SSE3 or all hardware intrinsics individually, Native AOT, and a separate Native AOT executable built without the comparison packages.

For the 21 [existing inputs](../2026-12-19-aac-filterbank/README.md#output-checks), the recorded errors were reused after verifying the input, PCM and timestamp hashes. The three additional AAC-LC inputs use untrimmed FFmpeg 6.1.1 float32 output with `-ignore_editlist 1` for M4A. Signal-to-error ratio is `10 log10(sum(reference²) / sum((output - reference)²))` in dB. For these three inputs Mediana scored 138.17–138.77 dB and ManagedCodecs 135.33–135.91 dB.

The [two HE-AAC controls](../2026-12-19-he-aac/README.md#output-verification) remain outside the speed comparison. ManagedCodecs rejected one and scored 14.17 dB on the other. The 22 timed inputs match in frame count, samples per channel, sampling frequency and channel count. ManagedCodecs produced identical PCM in JIT and Native AOT. Each API uses its own timestamp representation, so clock hashes are comparable only within one API.

## Reproduction

Use the [previous protocol](../2026-12-19-aac-filterbank/README.md#reproduction) with Mediana `f9d0ae21` and `45b4f31b`, ManagedCodecs.Aac and ManagedCodecs.Containers 0.19.0, Linux x64, SDK 11.0.101 and runtime 11.0.1. Native AOT uses the default instruction set. Use the [existing preparation steps](../2026-12-19-aac-startup/README.md#reproduction) plus the following three inputs generated with FFmpeg 6.1.1. Check hashes against [validation.csv](validation.csv).

```sh
data=tests/Mediana.Tests/Data
ffmpeg -nostdin -v error -stream_loop -1 -i "$data/Flac/mono-speech.flac" -t 15 -ar 44100 -ac 2 -c:a aac -b:a 128k -aac_pns 0 speech.m4a
ffmpeg -nostdin -v error -stream_loop -1 -i "$data/Waveform/music.wav" -t 20 -ar 44100 -ac 2 -c:a aac -b:a 192k -aac_pns 0 music.aac
ffmpeg -nostdin -v error -f lavfi -i 'anoisesrc=d=15:sample_rate=48000:a=0.4:color=pink:seed=12[l];anoisesrc=d=15:sample_rate=48000:a=0.3:color=white:seed=34[r];[l][r]amerge' -c:a aac -b:a 192k -aac_pns 0 noise.m4a
```

Pin each process to logical CPU 2 (P) or 8 (E) on the same Intel Core i5-12450H and set `DOTNET_PROCESSOR_COUNT=1`. Use [runs.csv](runs.csv) for order and repetitions. Each round shuffles cases and readers. The host was shared. Time opening a session on the same preloaded bytes, consuming the first sample of each decoded frame, and disposing the session. Exclude process launch, engine registration and output conversion. For warm decoding disable JIT tiering, run one untimed batch, collect garbage and report the median per session from five batches per process. For first output use tiering and a single frame without warm-up. Elapsed and CPU times are in microseconds. Managed allocations use `GC.GetTotalAllocatedBytes(true)` deltas per session. Peak RSS uses `Process.PeakWorkingSet64` in MiB for the entire process, including setup.

## AAC file coverage

[Corpus outcomes](corpus.csv) · [Timed ID3 checks](id3-checks.csv) · [ADTS packet API](../../../adts-reading.md)

The file coverage run includes the subsequent ADTS metadata change in `434f296a`. The speed tables above cover the decoder changes through `45b4f31b` only.

Among 86 regular files with .aac or .m4a extensions from the FATE suite and FFmpeg samples, ffprobe 6.1.1 identified 77 as AAC, seven as ALAC and two as unknown. FFmpeg decoded 70 AAC files to completion with error handling set to `-xerror`. Those 70 files contain 64 distinct SHA-256 digests. Repeated files had the same result within each decoder.

| Decoder | Completed files / 70 | Completed unique inputs / 64 | Matching sample counts, rates and channels / 64 |
| --- | ---: | ---: | ---: |
| Mediana `f9d0ae21` | 51 | 45 | 43 |
| Mediana `434f296a` | 53 | 47 | 45 |
| ManagedCodecs 0.19.0 | 52 | 48 | 46 |

Both libraries completed 44 distinct inputs. Mediana alone completed three and ManagedCodecs alone completed four. Neither completed the other 13. On two inputs both libraries emitted mono while FFmpeg emitted stereo. Completion means reaching EOF with nonempty output. The count comparison does not establish waveform accuracy.

The four inputs completed only by ManagedCodecs include two streams with missing initial SBR state (`37b28c6d3008`, `b08cde140f94`), one with an APE tag after ADTS audio (`79faa49c1eb2`) and one rejected at the AAC raw block boundary (`b45944f9938f`). Identifiers are input SHA-256 prefixes.

For reproduction, select the first audio stream with ffprobe and compare untrimmed sample counts with FFmpeg 6.1.1 using `-xerror -flags2 +skip_manual -threads 1`, plus `-ignore_editlist 1` on M4A. Map `0:a:0` to `-c:a pcm_f32le -f framecrc` and sum the durations. Load the same bytes into the Native AOT readers described above and decode once to EOF. For Mediana register ADTS and MP4 and use automatic container detection. For ManagedCodecs select the ADTS demuxer for .aac and MP4 for .m4a. The CSV records the last output rate and channel count, samples per channel, and frame count. The columns use `before`, `current` and `peer` in table order.

### Interleaved ID3

FATE `aac/id3v2.aac` has a 49-byte tag at byte 19,791 before zero-based packet 154. In `aac/id3v2_two_tags.aac`, two consecutive tags occupy 135 bytes at byte 30,025 before packet 234. Both files previously failed during header parsing. With the tags preserved on the following audio packet the decoder returned 234 and 469 frames respectively, at 48 kHz mono. PCM and frame timestamps matched the earlier decoder on a control with only those interleaved bytes removed. This held for both indexed and sequential reading under JIT, Native AOT and standalone Native AOT. Compared with FFmpeg on the original files, the peak absolute errors were 4.18 × 10⁻⁷ or less and zero respectively.

A separate standalone Native AOT check of `434f296a` reproduced the [PCM and timestamp hashes](validation.csv) on all 24 indexed inputs and on forward-only streams for the 20 ADTS inputs.
