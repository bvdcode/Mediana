# FFV1 entropy decoding

[Performance index](../../README.md) · [Matroska API](../../../matroska-ebml.md)

The FFV1 range decoder checks the extent of the 32-byte probability model
before decoding a symbol. It keeps the coding interval and code in locals
across bit decisions, then saves them at the end of the symbol. The decoded
bits, probability transitions, refill rules and supported integer width
follow the same FFV1 syntax. [RFC 9043 range coding](https://www.rfc-editor.org/rfc/rfc9043.html#section-3.8.1)

The Golomb–Rice decoder reads the unary prefix and remainder from a
64-bit lookahead word. It handles the 12-zero escape with its eight-bit
payload and checks the number of bits consumed against the actual input
length. [RFC 9043 Golomb–Rice coding](https://www.rfc-editor.org/rfc/rfc9043.html#section-3.8.2)

## CPU sampling

Linux process CPU-clock sampling recorded the instruction pointer about
every 1.1 ms during three complete baseline decodes. Function attribution
comes from the matching Native AOT symbol map. Each sampled run produced
the same framehash records as the uninstrumented decode. The shares below
describe sampled instruction pointers.

| Baseline case | Samples | Range bit reader | Range symbol reader | Plane decoder | Other |
| --- | ---: | ---: | ---: | ---: | ---: |
| Aerial, default range | 12,044 | 57.2% | 10.0% | 30.8% | 2.0% |
| Ducks, custom range | 9,590 | 60.0% | 9.7% | 28.5% | 1.8% |
| Ducks, Golomb–Rice | 7,861 | 0.0% | 0.0% | 37.3% | 62.7% |

On the Golomb–Rice input, the Golomb reader and context operations together
account for 60.6% of samples. The x64 Native AOT range symbol function had
four direct calls to the bit reader before the change and zero after it.
[Function counts and code sizes](profile.json)

## Complete file comparisons

Three process repetitions ran on logical CPU 2 of an Intel Core i5-12450H.
Each comparison decodes the same Matroska file to EOF and produces a SHA-256
record for every frame. Both Mediana builds use Linux x64 Release Native AOT.
FFmpeg 6.1.1 uses one decoding and one raw video output thread. Files are
RAM-backed. CPU includes user and system time. Peak RSS uses decimal MB.

| Input | Frames | FFmpeg CPU / elapsed / peak RSS | Mediana before CPU / elapsed / peak RSS | Mediana after CPU / elapsed / peak RSS | Mediana CPU change | Matroska bytes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Xiph Aerial 720p30 4:2:0, default range | 180 | 9.530 s / 9.531 s / 62.5 MB | 13.358 s / 13.358 s / 28.8 MB | 11.909 s / 11.951 s / 28.8 MB | -10.8% | 123,927,183 |
| Xiph Ducks 720p50 4:2:2, custom range | 100 | 7.648 s / 7.649 s / 67.7 MB | 10.649 s / 10.650 s / 32.9 MB | 9.369 s / 9.370 s / 31.9 MB | -12.0% | 98,210,502 |
| Xiph Foreman 352×288 4:2:0, default range | 300 | 1.644 s / 1.644 s / 57.3 MB | 2.230 s / 2.238 s / 22.5 MB | 2.003 s / 2.003 s / 22.7 MB | -10.2% | 20,134,319 |
| Xiph Ducks 720p50 4:2:2, Golomb–Rice control | 100 | 3.877 s / 3.878 s / 63.8 MB | 8.758 s / 8.779 s / 27.4 MB | 8.705 s / 8.706 s / 28.4 MB | -0.6% | 98,275,030 |

Every native picture hash, PTS and duration in the range-reader comparison
matches the independent FFmpeg decode. The Golomb–Rice control measures the
range-reader change on a different coder.

| Input | Frames | FFmpeg CPU / elapsed / peak RSS | Mediana before CPU / elapsed / peak RSS | Mediana after CPU / elapsed / peak RSS | Mediana CPU change | Matroska bytes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Xiph Ducks 720p50 4:2:2, Golomb–Rice context 0 | 100 | 3.865 s / 3.866 s / 64.3 MB | 8.644 s / 8.649 s / 28.3 MB | 6.071 s / 6.071 s / 27.3 MB | -29.8% | 98,275,030 |
| Xiph Aerial 720p30 4:2:0, Golomb–Rice context 1 | 180 | 5.477 s / 5.477 s / 64.5 MB | 11.923 s / 11.923 s / 28.7 MB | 8.839 s / 8.840 s / 28.7 MB | -25.9% | 121,514,136 |

The Golomb–Rice change produced byte-identical Mediana framehash output on both inputs. All native picture hashes match FFmpeg. Ducks PTS and durations also match. On Aerial, Mediana uses the declared 30 fps cadence and FFmpeg preserves the millisecond packet clock. The maximum differences are 0.333 ms in PTS and 0.333 ms in duration, within one input tick.

[Individual measurements](measurements.jsonl) · [Per-run validation](validation.jsonl) · [Output details](output-details.jsonl) · [Builds and inputs](metadata.json)

## Reproduction

Prepare Aerial and Ducks Take Off using the
[existing YUV4MPEG2 sources](../2026-12-12-ffv1-matroska/README.md#reproduction).
Encode Aerial and Foreman using the `ffv1-encode` operation. For the two
Ducks files use FFmpeg 6.1.1 with `-c:v ffv1 -level 3 -g 12 -slicecrc 1
-slices 4 -threads:v 1 -fflags +bitexact`. Use `-coder range_tab -context 1`
for the custom range input and `-coder rice -context 0` for the Rice input.
Encode the Rice Aerial input with the same options and `-coder rice -context 1`.
Confirm the complete input file digests in the manifest.

Build `Mediana.OperationComparison` from the named revisions in Release
for Linux x64 with Native AOT. Run `video-corpus INPUT.mkv FRAMEHASHES 0`.
For FFmpeg use `-fps_mode passthrough -enc_time_base 1:1000000000
-c:v rawvideo -f framehash -hash sha256` with one thread for input and
output. Compare all frame hashes and rational times and record process CPU,
elapsed time and peak RSS for each run.
