# Welch-windowed prediction in FLAC

[Audio workloads](../../audio.md) · [Native FLAC API](../../../audio-guide.md#writing-native-flac)

The linear prediction mode weights the block with a Welch window when
estimating autocorrelation. It quantizes the resulting predictor and evaluates
its actual encoded cost on the original samples. Residual generation also
uses the original samples. The weighted block uses the existing residual
workspace before that workspace receives residuals.
[Reference windowing](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/lpc.c) ·
[FLAC linear predictor syntax](https://www.rfc-editor.org/rfc/rfc9639.html#section-9.2.6)

## Reference parameter checks

FFmpeg 6.1.1 level 5 uses a linear predictor and allows Rice partition orders
up to eight. The diagnostic runs vary the predictor, block size and partition
limit on the same four PCM inputs. All encoded files decode to the exact input
samples. The table gives complete file sizes in bytes.

| Input | FFmpeg default | FFmpeg max partition order 2 | FFmpeg fixed prediction | FFmpeg 4096 samples and max partition order 2 |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg Samples Dungeon, 44.1 kHz 16-bit stereo | 5,554,803 | 5,558,525 | 6,514,885 | 5,562,574 |
| FATE 48 kHz 24-bit stereo | 4,398,228 | 4,402,097 | 4,607,697 | 4,400,703 |
| FFmpeg Samples 44.1 kHz 16-bit 5.1 channel identification | 193,831 | 196,695 | 201,732 | 193,950 |
| FFmpeg Samples 192 kHz 24-bit stereo | 2,792,012 | 2,792,641 | 3,279,741 | 2,789,150 |

On Dungeon and the 192 kHz track, imposing both the 4096-sample block size
and maximum partition order of two changes the reference file size by less
than 0.2%. The fixed-predictor configuration produces substantially larger
files on both tracks.
[All reference parameter runs](reference-ablation.jsonl)

## Compression on six complete tracks

The previous four corpus inputs are joined by the full 205.5-second When I
Grow Up track and a 96 kHz, 24-bit Rice2 input. Every encoded file decodes to the
exact S32LE source samples in FFmpeg. Mediana also decodes its own files to
those samples. FFprobe checks speaker layouts, sample precision, packet
timestamps and STREAMINFO totals.

| Input | Samples per channel | FFmpeg | FFmpeg 4096 / p≤2 | Mediana before | Mediana with Welch window | Δ Mediana |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| FFmpeg Samples Dungeon, 44.1 kHz 16-bit stereo | 3,730,860 | 5,554,803 | 5,562,574 | 6,090,170 | 5,526,346 | -9.3% |
| FATE 48 kHz 24-bit stereo | 1,343,998 | 4,398,228 | 4,400,703 | 4,592,498 | 4,397,596 | -4.2% |
| FFmpeg Samples 44.1 kHz 16-bit 5.1 channel identification | 257,411 | 193,831 | 193,950 | 191,376 | 189,723 | -0.9% |
| FFmpeg Samples 192 kHz 24-bit stereo | 883,968 | 2,792,012 | 2,789,150 | 3,147,886 | 2,784,881 | -11.5% |
| FFmpeg Samples When I Grow Up, 44.1 kHz 16-bit stereo | 9,062,784 | 23,435,130 | 23,473,804 | 23,861,489 | 23,420,977 | -1.8% |
| FFmpeg Samples 96 kHz 24-bit stereo Rice2 source | 960,000 | 1,564,288 | 1,568,151 | 1,747,171 | 1,567,535 | -10.3% |

The separate 32-bit stereo control verifies a 33-bit side plane and a
five-sample last block in both decoders.
[Wide PCM validation](wide-pcm-validation.json)

## Encoding performance

Eight fresh runs per engine and track use rotating order on logical CPU 2 of
an Intel Core i5-12450H. The values show median CPU time, elapsed time and
peak RSS in decimal MB. Both encoders read the same RAM-backed PCM WAVE
and finalize a native FLAC file. Mediana uses .NET 11 Linux x64 Native AOT.
FFmpeg uses one thread at compression level 5. The 4096 / p≤2 column
fixes the reference block size and limits the Rice partition order to two.

| Input | FFmpeg | FFmpeg 4096 / p≤2 | Mediana before | Mediana with Welch window |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg Samples Dungeon, 44.1 kHz 16-bit stereo | 178.2 ms / 180.4 ms / 58.5 MB | 174.9 ms / 177.5 ms / 58.8 MB | 257.1 ms / 258.7 ms / 21.2 MB | 265.5 ms / 269.2 ms / 21.2 MB |
| FATE 48 kHz 24-bit stereo | 106.8 ms / 108.3 ms / 58.7 MB | 106.4 ms / 107.4 ms / 58.7 MB | 114.1 ms / 114.8 ms / 21.3 MB | 113.9 ms / 114.5 ms / 21.1 MB |
| FFmpeg Samples 44.1 kHz 16-bit 5.1 channel identification | 55.0 ms / 56.0 ms / 59.2 MB | 54.6 ms / 55.6 ms / 59.0 MB | 15.6 ms / 15.9 ms / 21.3 MB | 15.2 ms / 15.5 ms / 21.4 MB |
| FFmpeg Samples 192 kHz 24-bit stereo | 81.4 ms / 82.8 ms / 59.2 MB | 81.9 ms / 82.9 ms / 58.8 MB | 75.2 ms / 75.8 ms / 21.3 MB | 76.4 ms / 77.1 ms / 21.2 MB |
| FFmpeg Samples When I Grow Up, 44.1 kHz 16-bit stereo | 395.5 ms / 398.6 ms / 59.0 MB | 387.9 ms / 392.4 ms / 59.4 MB | 664.3 ms / 666.1 ms / 21.4 MB | 686.0 ms / 689.0 ms / 21.3 MB |
| FFmpeg Samples 96 kHz 24-bit stereo Rice2 source | 77.6 ms / 79.5 ms / 59.0 MB | 77.9 ms / 78.8 ms / 58.8 MB | 62.9 ms / 63.3 ms / 22.3 MB | 63.3 ms / 63.7 ms / 22.3 MB |

Five CPU-clock profiles of the 205.5-second track per Mediana build use a
1.1 ms sample interval and the matching Native AOT symbol map. The sampled
runs reproduce the timed-file fingerprints.
[Profile counts](profile.json)

## Decoding the new output

Five alternating fresh-process pairs per track decode the same FLAC file
from the Welch mode to an interleaved S32LE file. Every decoded byte matches
the input PCM on every run.

| Input | FLAC bytes | FFmpeg | Mediana | Exact decoded S32LE bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg Samples Dungeon, 44.1 kHz 16-bit stereo | 5,526,346 | 121.7 ms / 122.5 ms / 55.3 MB | 146.5 ms / 163.0 ms / 20.7 MB | 29,846,880 |
| FATE 48 kHz 24-bit stereo | 4,397,596 | 68.3 ms / 69.2 ms / 55.3 MB | 59.8 ms / 60.2 ms / 20.7 MB | 10,751,984 |
| FFmpeg Samples 44.1 kHz 16-bit 5.1 channel identification | 189,723 | 38.3 ms / 38.9 ms / 55.8 MB | 14.1 ms / 14.5 ms / 20.7 MB | 6,177,864 |
| FFmpeg Samples 192 kHz 24-bit stereo | 2,784,881 | 55.3 ms / 56.1 ms / 54.9 MB | 40.9 ms / 41.3 ms / 20.7 MB | 7,071,744 |
| FFmpeg Samples When I Grow Up, 44.1 kHz 16-bit stereo | 23,420,977 | 265.5 ms / 266.7 ms / 55.3 MB | 362.1 ms / 363.1 ms / 22.3 MB | 72,502,272 |
| FFmpeg Samples 96 kHz 24-bit stereo Rice2 source | 1,567,535 | 47.5 ms / 48.3 ms / 55.0 MB | 27.6 ms / 27.9 ms / 22.3 MB | 7,680,000 |

[Individual measurements](measurements.jsonl) · [Ranges](ranges.jsonl) ·
[Per-run validation](validation.jsonl) · [Output fingerprints](output-details.jsonl) ·
[Builds and commands](metadata.json)

## Reproduction

Prepare the corpus inputs at their recorded sample rate, precision and channel
layout and verify their SHA-256 digests. Build both Mediana revisions for Linux
x64 Release Native AOT. Run the commands in the metadata on the same CPU
with RAM-backed input and output. Validate the full S32LE outputs and compare
the encoded frame and file sizes using the output details.
