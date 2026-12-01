# MP3 encoding vs libmp3lame · December 1, 2026

Mediana `9e51f1fb` · Intel Core i5-12450H, one E core (logical CPU `9`) ·
Ubuntu 24.04.5 LTS x64, Linux 6.8.0-149 · 39 GiB RAM ·
.NET 11.0.0 Release Native AOT. The reference is FFmpeg 6.1.1 with libmp3lame.

Both encoders process the same complete 30-second stereo PCM16 WAV at 48 kHz
and write MP3 at 192 kbit/s. Three fresh processes per tool alternate order.
CPU, elapsed time and peak RSS cover the complete process and final output.
Output fingerprints repeat across runs. Each output is independently decoded
by FFmpeg and aligned to the original 1,440,000 samples per channel. Alignment
uses the declared `iTunSMPB` trim for Mediana and FFmpeg's normal gapless decode
for libmp3lame. The SNR describes these two decoded waveforms.

| Input | libmp3lame CPU / elapsed / RSS | Mediana CPU / elapsed / RSS | Elapsed Δ | CPU Δ | libmp3lame / Mediana bytes | libmp3lame / Mediana SNR (dB) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Film soundtrack | 0.792 s / 0.819 s / 56.5 MB | 0.824 s / 0.856 s / 23.7 MB | +4.6% | +4.0% | 721,229 / 721,216 | 27.39 / 31.23 |
| Synthesized stereo tones and transients | 0.580 s / 0.581 s / 56.5 MB | 0.638 s / 0.650 s / 23.9 MB | +11.9% | +10.0% | 721,197 / 721,216 | 30.46 / 61.18 |

[Raw timings](measurements.jsonl) · [Decoded quality](quality.jsonl) ·
[Host settings and input SHA-256](metadata.json)

The film sample starts 90 seconds into the stereo PCM16 FLAC derived from
[Big Buck Bunny](../../../real-hd.md). The synthetic input combines continuous
tones at 53 and 73 Hz in both channels, distinct left and right tones, and
exponentially decaying transients with different periods on each channel.
Both are newly prepared inputs. The [November snapshot](../../../mp3-encoding.md#verification-and-measurements)
shows the original histogram-selection experiment on its separate input.
