# Lossless ALAC encoding to classic MP4

[Audio workloads](../../audio.md) · [ALAC contracts](../../../alac.md)

The complete stereo sources are the [FATE Inside Track](https://fate-suite.ffmpeg.org/lossless-audio/inside.m4a)
and the [FFmpeg Samples Dungeon track](https://samples.ffmpeg.org/flac/01_-_dungeon.ogg).
Both are prepared as 44.1 kHz interleaved PCM16 WAVE. The timed operations open
that WAVE and write faststart M4A. Both encoders use a 4,096-sample full frame
and retain the exact length of the last partial packet. FFmpeg independently
decodes each output and recovers the complete source SHA-256 of the PCM.
All audio packets have the expected presentation and decode sample positions
and durations, with no added priming or padding.

Five fresh-process pairs alternate order on logical CPU 2 of an Intel Core
i5-12450H. Mediana `339d65a8` uses Linux x64 .NET 11 Native AOT. FFmpeg 6.1.1
uses one encoder thread. Resource measurements include opening the input,
encoding, writing and finalizing MP4. Output validation runs outside timing.

## Matched lossless results

Values are median CPU ms / elapsed ms / peak RSS MB / encoded audio payload
bytes / complete M4A bytes.

| Source | Samples per channel | FFmpeg | Mediana |
| --- | ---: | ---: | ---: |
| Full FATE inside stereo PCM16 to ALAC M4A | 524,277 | 77.83 / 78.64 / 55.6 / 1,270,478 / 1,271,741 | 33.43 / 34.03 / 17.7 / 1,352,576 / 1,354,793 |
| Full FFmpeg Samples Dungeon stereo PCM16 to ALAC M4A | 3,730,860 | 327.25 / 327.95 / 55.6 / 5,801,120 / 5,805,579 | 180.07 / 180.44 / 21.6 / 6,383,000 / 6,394,613 |

## Signed32 bit-exact check

A separate 48 kHz stereo control contains 18,731 signed32 samples per
channel, including a full frame of deterministic full-range noise, tones
with nonzero low bytes and a partial final packet. Mediana and FFmpeg both
decode the same source bytes, including the least significant bits. The
M4A declares a 32-bit sample depth and its packet timeline is sample-exact.

[Process measurements](measurements.jsonl) · [Full PCM and timeline checks](validation.jsonl) ·
[Signed32 control](signed32-validation.jsonl) · [Commands and source identities](metadata.json)

## Reproduction

Decode the source to PCM16 with `ffmpeg -i SOURCE -map 0:a:0 -map_metadata -1 -c:a pcm_s16le input.wav`.
Run `Mediana.OperationComparison alac-encode input.wav mediana.m4a` and
`ffmpeg -threads 1 -i input.wav -map 0:a:0 -map_metadata -1 -c:a alac -threads 1 -movflags +faststart reference.m4a`.
Decode both outputs to PCM16 and compare their bytes with the original WAVE
samples. Use FFprobe packet timestamps, durations and sizes to verify the
sample grid and separate encoded payload from MP4 overhead.
