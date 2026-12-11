# Lossless FLAC encoding into Ogg

[Audio workloads](../../audio.md) · [Ogg FLAC contract](../../../ogg-reading.md#writing-flac)

The full [Dungeon music track](https://samples.ffmpeg.org/flac/01_-_dungeon.ogg)
and the full [24-bit FATE stereo track](https://fate-suite.ffmpeg.org/filter/seq-3341-7_seq-3342-5-24bit.flac)
are prepared as WAVE input. Both encode paths produce lossless FLAC in Ogg.
The entire PCM output from FFmpeg matches the corresponding WAVE samples
for both encoders. Mediana independently decodes its own files to the same
signed32 fingerprint. Every coded packet has sample-accurate timing. The
validation also checks the Mediana Ogg page sequence, continuation flags and
final granule.

Five fresh-process pairs alternate order on logical CPU 2 of an Intel Core
i5-12450H. Mediana `c8724553` uses .NET 11 Linux x64 Native AOT and frames of up to
4,096 samples. FFmpeg 6.1.1 uses its native FLAC encoder at level 5 with one
thread. The timed operations open the WAVE, encode it and finish the Ogg
output. Decoding and validation run outside timing.

## Compared with FFmpeg

Values are median CPU ms / elapsed ms / peak RSS MB / encoded audio payload
bytes / Ogg file bytes.

| Input | Samples per channel | FFmpeg | Mediana |
| --- | ---: | ---: | ---: |
| FFmpeg Samples Dungeon stereo PCM16 to FLAC in Ogg | 3,730,860 | 167.00 / 167.73 / 59.1 / 5,554,743 / 5,579,660 | 176.25 / 176.62 / 21.1 / 6,527,212 / 6,578,011 |
| Full FATE 24-bit stereo to FLAC in Ogg | 1,343,998 | 103.86 / 104.58 / 59.1 / 4,398,168 / 4,417,696 | 87.10 / 87.52 / 21.4 / 4,651,331 / 4,678,748 |

## Before and after packet-code optimization

The encoder inspects sample variation and wasted bits in 128-bit lanes. It
accumulates Rice partition sums while constructing the folded residuals and
writes short unary and remainder codes together. The initial and optimized
Mediana builds emit the same complete Ogg files. Five paired runs use the
same core and alternating order. Values are median CPU ms / elapsed ms /
peak RSS MB.

| Input | Initial Mediana | Optimized Mediana | CPU change |
| --- | ---: | ---: | ---: |
| FFmpeg Samples Dungeon stereo PCM16 to FLAC in Ogg | 227.14 / 227.58 / 21.2 | 176.14 / 176.54 / 21.1 | -22.5% |
| Full FATE 24-bit stereo to FLAC in Ogg | 102.64 / 103.03 / 21.2 | 84.78 / 85.20 / 21.5 | -17.4% |

## Continued-packet control

A 4,730-sample, eight-channel signed32 noise input requires an audio packet
larger than a full Ogg page. FFmpeg recovers every original sample. The page
check verifies packet continuation and the final granule. The final FLAC
frame preserves the remaining 634 samples.

[Process timings](measurements.jsonl) · [Full PCM, clocks and packet validation](validation.jsonl) ·
[Before and after measurements](before-after-measurements.jsonl) · [File fingerprints](before-after-validation.jsonl) ·
[Profile counts](profile.json) · [32-bit continued-packet check](continued-packet-control.json) ·
[Commands and source identities](metadata.json)

## Reproduction

Decode the respective source to `pcm_s16le` or `pcm_s32le` in a WAVE file.
Run `Mediana.OperationComparison flac-ogg-encode input.wav output.ogg` for
PCM16 and append `24` for the 24-bit samples in PCM32 storage. The reference
command and input fingerprints are in the run metadata. Read packet timestamps,
durations and payload sizes with FFprobe. Decode the entire track to S32LE
and compare with the signed32 representation of the WAVE source.
