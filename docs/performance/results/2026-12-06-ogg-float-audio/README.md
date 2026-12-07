# Ogg Opus and Vorbis corpus comparison

Mediana `2522c6d7` ran in Linux x64 Native AOT on .NET 11. FFmpeg 6.1.1 used
libopus 1.4, the native Vorbis decoder and libvorbis 1.3.7 for reference encoding.
Five fresh-process decode pairs alternated execution order on logical CPUs 2 and 4,
two physical P cores of an Intel Core i5-12450H. Inputs and outputs were RAM-backed.
Each measured command demuxed the complete Ogg input and wrote interleaved Float32
PCM, one or two channels as indicated below.

## Inputs

The FATE files are [CELT tones](https://fate-suite.ffmpeg.org/audiomatch/tones_opus_48000_stereo.opus),
[Vorbis chapter speech](https://fate-suite.ffmpeg.org/vorbis/vorbis_chapter_extension_demo.ogg)
and [stereo Vorbis](https://fate-suite.ffmpeg.org/ogg-vorbis/tos.ogg). Two more Opus
inputs come from encoding the chapter speech as SILK and hybrid. The packet TOC
identifies all 101 packets in the CELT track as CELT, all 993 packets in the SILK
track as SILK and all 993 packets in the hybrid track as hybrid.

| Input | Bytes | SHA-256 |
| --- | ---: | --- |
| `tones_opus_48000_stereo.opus` | 31,791 | `26135d46f1e3ce408e3d32a3f0149297c5423b141f31bf652714c4841aa5eae7` |
| `speech-silk.opus` | 40,949 | `14426468ccc784e204003fb9f5ee54ed0ab419ae07ab4a79b0aaef9119c67d1b` |
| `speech-hybrid.opus` | 91,655 | `b52b70970c91ade110e82902bd20c3826c04a1caaa3ec85b261f2385f009568b` |
| `vorbis_chapter_extension_demo.ogg` | 106,967 | `b3490672085ff1377f6d23f2d4738129a1b96d3e735711654f535f42228730df` |
| `tos.ogg` | 40,295 | `2e9e3aa9b7212698c6dbc0ebc64a48bd3d7c69a0bb71699a08e74bb1785216c1` |

The [FATE Opus cover-art input](https://fate-suite.ffmpeg.org/cover_art/ogg_vorbiscomment_cover.opus)
ends with the Ogg end-of-stream flag clear. Mediana reports an unfinished logical
stream for that input. Complete generated Ogg inputs provide the SILK timing row.

## Decode results

FFmpeg uses `-c:a libopus -request_sample_fmt flt` or `-c:a vorbis` before the
input and `-c:a pcm_f32le -f f32le` for the output. The sample count matches
in every pair. SILK PCM bytes are identical. The other comparisons fall within
the codec fixture tolerances of relative L2 at most `0.00001` and maximum
error at most `0.000003 × max(1, reference peak)`.

| Workload | Sample rate (Hz) | Channels | Samples per channel | Max error | Relative L2 |
| --- | ---: | ---: | ---: | ---: | ---: |
| `opus-decode-ogg` | 48,000 | 2 | 96,000 | 1.49e-07 | 9.39e-08 |
| `opus-decode-silk-ogg` | 48,000 | 1 | 952,758 | 0 | 0 |
| `opus-decode-hybrid-ogg` | 48,000 | 1 | 952,758 | 5.96e-08 | 2.16e-08 |
| `vorbis-decode-ogg` | 44,100 | 1 | 875,346 | 2.38e-07 | 1.56e-07 |
| `vorbis-decode-stereo-ogg` | 44,100 | 2 | 133,760 | 1.19e-07 | 1.51e-07 |

Median CPU and elapsed time are in milliseconds. RSS uses decimal MB.

| Workload | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS |
| --- | ---: | ---: |
| `opus-decode-ogg` | 37.9 / 38.9 / 54.8 | 16.5 / 12.7 / 13.6 |
| `opus-decode-silk-ogg` | 64.1 / 62.4 / 54.9 | 82.6 / 46.8 / 14.3 |
| `opus-decode-hybrid-ogg` | 79.6 / 84.8 / 55.1 | 95.8 / 64.2 / 14.3 |
| `vorbis-decode-ogg` | 49.4 / 47.2 / 55.7 | 34.5 / 21.3 / 13.9 |
| `vorbis-decode-stereo-ogg` | 38.2 / 38.5 / 56.0 | 14.8 / 11.8 / 13.6 |

[Individual measurements](measurements.jsonl) · [Sample validation](validation.jsonl) ·
[Inputs and command metadata](metadata.json)

## Encode reference

Resample the FATE chapter to mono 48 kHz PCM16 once. The prepared WAVE has
SHA-256 `3e821ee8f6d6bdb8e727ec91d224c304c300e9ea3522d9390b1c9fdf181b9ef9`.

```sh
ffmpeg -nostdin -v error -xerror -threads 2 -c:a vorbis -i vorbis_chapter_extension_demo.ogg \
  -map 0:a:0 -map_metadata -1 -c:a pcm_s16le -ar 48000 speech-48k.wav
ffmpeg -nostdin -v error -xerror -threads 2 -i speech-48k.wav -map 0:a:0 -map_metadata -1 \
  -c:a libopus -application voip -b:a 16k -cutoff 8000 -frame_duration 20 -fflags +bitexact speech-silk.opus
ffmpeg -nostdin -v error -xerror -threads 2 -i speech-48k.wav -map 0:a:0 -map_metadata -1 \
  -c:a libopus -application audio -b:a 36k -cutoff 20000 -frame_duration 20 -fflags +bitexact speech-hybrid.opus
ffmpeg -nostdin -v error -xerror -threads 2 -i speech-48k.wav -map 0:a:0 -map_metadata -1 \
  -c:a libvorbis -q:a 4 -fflags +bitexact speech-vorbis.ogg
```

Five fresh processes per setting produced byte-identical files within each
setting. Each output decoded back to 952,758 samples at the input sample rate.
SNR uses the aligned Float32 representation of the prepared WAVE. These are
three encoding settings at different output sizes and quality levels.
Mediana's Opus and Vorbis encode operations are planned.

| Workload | Reference CPU (ms) / elapsed (ms) / RSS (MB) | Output bytes | SNR (dB) |
| --- | ---: | ---: | ---: |
| `opus-encode-ogg` | 258.4 / 267.2 / 55.7 | 40,949 | 6.56 |
| `opus-encode-hybrid-ogg` | 278.8 / 290.9 / 56.0 | 91,655 | 13.76 |
| `vorbis-encode-ogg` | 149.7 / 151.3 / 56.4 | 176,851 | 24.52 |

[Encoder reference runs](encode-reference.jsonl) · [Audio comparisons](../../audio.md)
