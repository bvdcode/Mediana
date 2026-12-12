# FFV1 in Video for Windows Matroska and shared CRC

[Performance index](../../README.md) · [Matroska API](../../../matroska-ebml.md)

Matroska reads FFV1 in the `V_MS/VFW/FOURCC` codec mapping by removing
the little-endian bitmap header from `CodecPrivate` and passing the
configuration and original packets to the FFV1 decoder. The bitmap
geometry must agree with the Matroska track. Regression fixtures cover
FFV1 versions 1 and 3 and seek recovery through dependent pictures.
Both five-picture fixtures match the independent FFmpeg hashes and timing
through EOF in Native AOT. The managed tests also restart at earlier keyframes.
[Matroska codec mapping](https://www.matroska.org/technical/codec_specs.html#v_msvfwfourcc) · [FFV1 specification](https://www.rfc-editor.org/rfc/rfc9043.html)

## Decode Video for Windows Matroska

The two complete FFmpeg Samples inputs were copied from AVI to Matroska
without re-encoding. The third input is a complete 100-picture selection
from Xiph Ducks Take Off encoded by FFmpeg with a 12-picture GOP and four
CRC-protected slices. All 150 decoded native picture hashes, presentation
timestamps and durations match FFmpeg.

| Input | Frames | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Matroska bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg Samples YUV444 range-coded | 25 | 0.081 s / 0.084 s / 56.0 MB | 0.062 s / 0.063 s / 19.9 MB | 82,717 |
| FFmpeg Samples YUV444 Golomb–Rice | 25 | 0.061 s / 0.061 s / 56.4 MB | 0.048 s / 0.048 s / 20.1 MB | 151,445 |
| Xiph Ducks Take Off 720p50 4:2:2 | 100 | 7.417 s / 7.422 s / 65.3 MB | 10.435 s / 10.435 s / 30.3 MB | 98,919,358 |

The separate `ffv1.3-11ec.avi` sample contains slice checksum failures.
They persist after copying its packets into Matroska. FFmpeg reports a
slice CRC mismatch at 40 ms, and Mediana rejects the damaged stream when
reading the second picture.
[FFmpeg Samples FFV1 directory](https://samples.ffmpeg.org/avi/ffv1/)

## Shared CRC

FFV1, Ogg and MPEG-TS share the eight-byte table traversal for the
non-reflected IEEE polynomial `0x04C11DB7`. FFV1 and Ogg start with a
zero remainder. MPEG-TS starts with all bits set.

All three process repetitions ran on logical CPU 2 of an Intel Core
i5-12450H. Both Mediana builds use Linux x64 Release Native AOT. FFmpeg
6.1.1 uses a single encoding and decoding thread. Inputs and outputs
are RAM-backed. CPU includes user and system time. Peak RSS uses
decimal MB. The values below are medians.

| Operation and source | FFmpeg CPU / elapsed / peak RSS | Mediana before CPU / elapsed / peak RSS | Mediana after CPU / elapsed / peak RSS | Mediana CPU change |
| --- | ---: | ---: | ---: | ---: |
| Encode Xiph Aerial 720p30 4:2:0 | 8.209 s / 8.215 s / 206.7 MB | 9.841 s / 9.850 s / 19.8 MB | 9.647 s / 9.647 s / 19.8 MB | -2.0% |
| Decode Xiph Aerial 720p30 4:2:0 | 9.407 s / 9.411 s / 62.1 MB | 13.514 s / 13.519 s / 28.7 MB | 13.369 s / 13.370 s / 28.2 MB | -1.1% |
| Encode Xiph Ducks 720p50 4:2:2 | 6.411 s / 6.412 s / 208.9 MB | 7.743 s / 7.743 s / 20.4 MB | 7.538 s / 7.538 s / 20.2 MB | -2.6% |
| Decode Xiph Ducks 720p50 4:2:2 | 7.453 s / 7.456 s / 64.8 MB | 10.621 s / 10.622 s / 30.5 MB | 10.466 s / 10.467 s / 28.8 MB | -1.5% |

For encode, all FFmpeg and Mediana outputs independently decode to the
exact source samples. Both Mediana builds generate the same Matroska
bytes across all repetitions. For decode, both builds and FFmpeg read
the same complete Matroska file and match every native hash, PTS and
duration across all 280 pictures.

| Source | FFmpeg MKV bytes | Mediana MKV bytes, before and after | Native frames |
| --- | ---: | ---: | ---: |
| Xiph Aerial 720p30 4:2:0 | 123,584,817 | 123,927,183 | 180 |
| Xiph Ducks 720p50 4:2:2 | 100,054,827 | 100,475,984 | 100 |

[Process measurements](measurements.jsonl) · [Per-run validation](validation.jsonl) · [Output details](output-details.jsonl) · [Builds and input digests](metadata.json)

## Reproduction

Prepare the 180-picture Aerial and 100-picture Ducks YUV4MPEG2 inputs as
in the [preceding measurement](../2026-12-12-ffv1-matroska/README.md#reproduction).
Build the named revisions of `Mediana.OperationComparison` in Release
for Linux x64 with Native AOT. Use the public comparison entry points
`ffv1-encode INPUT.y4m OUTPUT.mkv FRAMES` and
`video-corpus INPUT.mkv FRAMEHASHES 0`.

For the two FFmpeg Samples inputs, use `-map 0:v:0 -c copy -fflags +bitexact`
to copy the video from the original AVI into Matroska. For Ducks, use
`-c:v ffv1 -level 3 -coder range_def -context 0 -g 12 -slicecrc 1 -slices 4`
in the reference command. Use `-g 1` for the reference encode comparison.
Check the prepared input SHA-256 values from the manifest before comparing.
For reference decoding use `-fps_mode passthrough -enc_time_base 1:1000000000
-c:v rawvideo -f framehash -hash sha256` with one input decoder and output
encoder thread.
