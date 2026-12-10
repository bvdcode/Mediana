# HEVC base-view decoding

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Previous FATE inventory](../2026-12-10-hevc-v1-extensions/README.md)

The HEVC video decoder selects layer-zero parameter sets and coded pictures.
Annex B access-unit boundaries follow the base layer. Length-prefixed inputs
retain the container clock and count every NAL toward the packet limit.
Other coded layers trigger one diagnostic per decoder. This is the Annex A
base-layer decoding process. Dependent views require inter-layer picture
references and remain open. [ITU-T H.265 §7.4.2.4.4 and Annex F](https://www.itu.int/rec/T-REC-H.265)

All nine ITU `MVHEVCS` inputs reconstruct the base view exactly across 371
pictures. The original inputs contain two, three or six coded layers. Native
YUV matches both the ITU base-view digests and FFmpeg 6.1.1 on all nine inputs.
The four matching FATE originals add 208 verified base-view pictures.
All 9,314 pictures across the other 184 FATE inputs retain their verified
output. [ITU validation](itu-base-checks.jsonl) · [FATE inventory](fate-verification.jsonl) ·
[ITU conformance files](https://www.itu.int/wftp3/av-arch/jctvc-site/bitstream_exchange/)

FFmpeg 8.0 verifies both published views on A, B, C, E and F. It verifies
the base view on D and rejects the dependent view's SPS combination. It
reports a two-layer limit on G, H and I. [Independent view checks](reference-checks.jsonl) ·
[FFmpeg 8.0 HEVC decoder](https://github.com/FFmpeg/FFmpeg/tree/n8.0/libavcodec/hevc)

FFmpeg 8.0 remuxes `MVHEVCS_B.bit` into 64 MP4 samples containing both coded
layers. In the complete MP4 decode Mediana matches all 64 base-view frame
hashes, presentation times and durations. The reference keeps the container
time base with `-enc_time_base demux`. [MP4 verification](mp4-verification.json)

The CLI exports a 1024×768 PNG from the six-layer Annex B stream and
from a seek to 1 second in the two-layer MP4. Both operations report base
layer selection. All 196 HEVC tests pass.

## Complete base-view decode

Three alternating fresh-process pairs use logical CPUs 2 and 4 of an Intel
Core i5-12450H. Mediana runs as Linux x64 .NET 11 Native AOT at `ccedc619`.
FFmpeg 6.1.1 uses two decoder threads and one rawvideo output thread. Both
write the same native YUV to EOF. Annex B provides no container timestamps.
Values are medians.

| Input | Coded layers | Base pictures | Input bytes | Decoded bytes | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `MVHEVCS_A.bit` | 2 | 48 | 214,382 | 56,623,104 | 174.6 ms / 174.3 ms / 86.6 MB | 393.4 ms / 391.3 ms / 27.5 MB |
| `MVHEVCS_B.bit` | 2 | 64 | 616,300 | 75,497,472 | 285.7 ms / 280.6 ms / 79.3 MB | 1,119.3 ms / 1,112.6 ms / 19.8 MB |
| `MVHEVCS_C.bit` | 2 | 30 | 222,569 | 35,389,440 | 127.5 ms / 127.3 ms / 80.4 MB | 261.7 ms / 256.1 ms / 22.7 MB |
| `MVHEVCS_D.bit` | 2 | 25 | 11,059 | 29,491,200 | 87.0 ms / 85.8 ms / 83.3 MB | 100.4 ms / 99.3 ms / 25.2 MB |
| `MVHEVCS_E.bit` | 2 | 48 | 240,393 | 56,623,104 | 177.4 ms / 173.9 ms / 85.8 MB | 401.2 ms / 395.9 ms / 27.0 MB |
| `MVHEVCS_F.bit` | 2 | 48 | 268,751 | 56,623,104 | 179.1 ms / 183.1 ms / 86.0 MB | 399.7 ms / 394.1 ms / 26.7 MB |
| `MVHEVCS_G.bit` | 3 | 49 | 29,761 | 57,802,752 | 122.3 ms / 121.7 ms / 88.2 MB | 200.6 ms / 196.3 ms / 26.0 MB |
| `MVHEVCS_H.bit` | 3 | 50 | 380,308 | 156,672,000 | 382.2 ms / 377.5 ms / 114.6 MB | 955.0 ms / 950.7 ms / 41.3 MB |
| `MVHEVCS_I.bit` | 6 | 9 | 20,449 | 10,616,832 | 69.8 ms / 69.4 ms / 84.9 MB | 57.9 ms / 57.8 ms / 25.3 MB |

[Process measurements](measurements.jsonl) · [Byte validation](validation.jsonl) · [Commands and fingerprints](metadata.json)

## Single-layer controls

Three further process pairs compare the earlier Native AOT build
`1b70c0d4` and the updated build on FATE AMP and Main 4:2:2 10.
Both checks use complete frame hashes and preserve every native sample.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| `AMP_A_Samsung_6.bit` | 3,889.4 ms / 3,885.0 ms / 81.9 MB | 3,928.9 ms / 3,925.7 ms / 81.8 MB | +1.0% |
| `Main_422_10_A_RExt_Sony_1.bin` | 2,286.9 ms / 2,284.7 ms / 92.1 MB | 2,258.6 ms / 2,256.5 ms / 92.3 MB | -1.2% |

[Process measurements](control-measurements.jsonl) · [Frame validation](control-validation.jsonl) · [Commands](control-metadata.json)

## CPU profile

Three separate launches per input collect `ITIMER_PROF` samples at a nominal
2,503 μs interval. Each run preserves the verified native YUV hash. B uses
one IDR and 63 CRA pictures in the base view. The sample-plane store accounts
for 109 of its 1,297 samples. Intra-neighbour reads and prediction-region
checks account for another 188, and the planar and angular predictors for
146. On A, two interpolation functions account for 54 of 457 samples.
[ELF leaf sample counts](profile.json)
