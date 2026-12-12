# Linear prediction in FLAC encoding

[Audio workloads](../../audio.md) · [Native FLAC API](../../../audio-guide.md#writing-native-flac)

`FlacEncoderFactory.EnableLinearPrediction` adds a candidate predictor of up
to eight taps. The encoder fits coefficients from block autocorrelation,
quantizes them to the FLAC coefficient representation, then compares the
encoded residual cost including the coefficient header. Fixed prediction and
verbatim remain available. The encoder rejects predictors whose residuals
fall outside FLAC's signed one's-complement range.
[Linear predictors and coded residuals in RFC 9639](https://www.rfc-editor.org/rfc/rfc9639.html#section-9.2.6)

## Compression

The four complete tracks from
[the native FLAC comparisons](../2026-12-12-flac-native/README.md) are encoded
from identical PCM WAVE inputs. FFmpeg independently decodes every encoded
file to the exact source PCM. Mediana also decodes its linear mode output
to those samples. Packet timestamps, durations, speaker locations and
finalized STREAMINFO totals are checked.

| Input | FFmpeg level 5 bytes | Mediana fixed bytes | Mediana linear bytes | Change from fixed |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg Samples Dungeon, 44.1 kHz 16-bit stereo | 5,554,803 | 6,527,314 | 6,090,170 | -6.7% |
| FATE 48 kHz 24-bit stereo | 4,398,228 | 4,651,433 | 4,592,498 | -1.3% |
| FFmpeg Samples 44.1 kHz 16-bit 5.1 channel identification | 193,831 | 201,178 | 191,376 | -4.9% |
| FFmpeg Samples 192 kHz 24-bit stereo | 2,792,012 | 3,279,756 | 3,147,886 | -4.0% |

Both Mediana fixed builds produce identical files. The two linear builds
likewise produce identical files for each input and across repetitions.

## Encoding performance

6 fresh-process runs per build and input rotate their
order on logical CPU 2 of an Intel Core i5-12450H. Results are medians of
process CPU time, elapsed time and peak RSS in decimal MB. The timed run
reads WAVE and finalizes a native FLAC file on RAM-backed storage.
The reference is FFmpeg 6.1.1 at compression level 5, with one thread.
Mediana builds use .NET 11 Linux x64 Native AOT.
[Reference FLAC encoder](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/flacenc.c)

| Input | FFmpeg level 5 | Previous fixed | Final fixed | Initial linear | Final linear |
| --- | ---: | ---: | ---: | ---: | ---: |
| FFmpeg Samples Dungeon, 44.1 kHz 16-bit stereo | 168.5 ms / 169.1 ms / 59.2 MB | 172.1 ms / 172.4 ms / 20.8 MB | 165.9 ms / 166.2 ms / 21.0 MB | 362.9 ms / 363.2 ms / 21.1 MB | 241.7 ms / 242.1 ms / 21.1 MB |
| FATE 48 kHz 24-bit stereo | 102.1 ms / 102.7 ms / 58.9 MB | 81.2 ms / 81.5 ms / 21.2 MB | 79.6 ms / 79.9 ms / 21.2 MB | 141.6 ms / 141.8 ms / 21.1 MB | 108.1 ms / 108.4 ms / 21.5 MB |
| FFmpeg Samples 44.1 kHz 16-bit 5.1 channel identification | 53.1 ms / 53.8 ms / 59.0 MB | 13.6 ms / 13.9 ms / 21.1 MB | 13.7 ms / 14.0 ms / 20.8 MB | 17.4 ms / 17.9 ms / 21.0 MB | 14.9 ms / 15.2 ms / 21.4 MB |
| FFmpeg Samples 192 kHz 24-bit stereo | 77.8 ms / 78.5 ms / 59.6 MB | 54.4 ms / 54.7 ms / 21.1 MB | 52.9 ms / 53.2 ms / 21.1 MB | 100.2 ms / 101.9 ms / 21.2 MB | 71.4 ms / 71.7 ms / 21.1 MB |

The optimized path vectorizes Rice parameter cost calculations. Linear
prediction computes blocks of folded residuals and reuses them during bit
writing. A stereo frame can use 128 KiB of additional encoder workspace
when linear prediction is enabled.

Vector prediction uses binary64 to calculate exact integral sums before
applying FLAC's arithmetic shift. With up to eight signed 15-bit coefficients
and 33-bit side-channel samples, the sum has magnitude at most 2^49.
Within this range, adding 3 × 2^51 places every integral sum in the unit-spaced
binary64 interval between 2^52 and 2^53. Subtracting the bit representation
of the bias recovers the signed integer. A separate full-range stereo control
covers 33-bit side data and a five-sample final block.
[Wide PCM validation](wide-pcm-validation.json)

Five sampled Dungeon runs per build used a 1.1 ms CPU timer and the matching
Native AOT symbol map. Samples are attributed to their executing functions.
Every sampled run matched the file fingerprint from timing.
[Profile counts](profile.json)

## Decoding linear-mode output

Five fresh-process pairs decode the same linear-mode FLAC file to interleaved
S32LE. Every byte matches the source in every repetition. The figures include
startup and PCM file writing.

| Input | FLAC bytes | FFmpeg | Mediana | Exact S32LE bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg Samples Dungeon, 44.1 kHz 16-bit stereo | 6,090,170 | 112.4 ms / 113.0 ms / 55.3 MB | 128.8 ms / 129.0 ms / 19.9 MB | 29,846,880 |
| FATE 48 kHz 24-bit stereo | 4,592,498 | 60.3 ms / 61.0 ms / 55.1 MB | 51.1 ms / 51.4 ms / 19.9 MB | 10,751,984 |
| FFmpeg Samples 44.1 kHz 16-bit 5.1 channel identification | 191,376 | 36.6 ms / 37.3 ms / 55.7 MB | 13.4 ms / 13.6 ms / 20.0 MB | 6,177,864 |
| FFmpeg Samples 192 kHz 24-bit stereo | 3,147,886 | 52.2 ms / 52.9 ms / 55.2 MB | 37.3 ms / 37.6 ms / 20.0 MB | 7,071,744 |

[Individual process measurements](measurements.jsonl) · [Ranges](ranges.jsonl) ·
[Per-run validation](validation.jsonl) · [Output fingerprints](output-details.jsonl) ·
[Builds and commands](metadata.json)

## Reproduction

Prepare the corpus tracks at the precision and layout recorded in the
output details. Build the listed Mediana revisions for Linux x64 with
Native AOT and run the recorded commands using the same logical CPU and
storage. Compare full S32LE outputs with the prepared WAVE. Use FFprobe
to check each file's sample count, packet timeline and speaker mask.
