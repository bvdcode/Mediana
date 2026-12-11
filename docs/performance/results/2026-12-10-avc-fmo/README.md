# H.264 slice groups and arbitrary slice order

[Annex B comparisons](../../video-avc-annexb.md) · [AVC reports](../../reports-avc.md) ·
[AVCv1 and FRExt inventory](../2026-12-06-avc-itu/README.md)

Mediana decodes the seven CAVLC slice-group map types in H.264. The access-unit
reader recognizes picture boundaries from the first-VCL rules even when slices
arrive out of macroblock address order. Reconstruction follows the slice-group
map and constrains prediction to available neighbors in the current slice.
The deblocking pass visits mapped pictures in address order and applies the
settings of the slice that owns each macroblock.
[ITU-T H.264 sections 6.4.8, 7.4.1.2.4, 8.2.2 and 8.7](https://www.itu.int/rec/T-REC-H.264-202606-I/en)

## Complete ITU streams

The three original streams contain 717 pictures. Mediana, JM 19.1 and the
reconstructed YUV supplied with each archive match byte for byte. The first
stream exercises all seven map types. JM is the H.264 reference software.
Five alternating fresh-process pairs run on logical CPU 0 of an Intel Core
i5-12450H. Both decoders read to EOF and write native YUV. Mediana uses Linux
x64 .NET 11 Native AOT. JM uses GCC 13.3.0. Values are medians.

| Input | Encoded bytes | Pictures | JM CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| FM1_BT_B | 447,469 | 400 | 135.0 ms / 135.3 ms / 15.5 MB | 131.6 ms / 131.9 ms / 20.8 MB |
| FM1_FT_E | 233,023 | 300 | 92.2 ms / 92.5 ms / 25.6 MB | 68.0 ms / 68.4 ms / 17.6 MB |
| FM2_SVA_C | 10,145 | 17 | 10.2 ms / 10.7 ms / 18.1 MB | 10.5 ms / 11.0 ms / 16.6 MB |

## Regression checks

The same build reproduces all 18,875 picture hashes from 189 previously
verified AVCv1 and FRExt streams. It also reproduces the output of the six
recently supported monochrome and frame-number-gap streams. Together with
the three FMO vectors, this verifies 198 of the 201 AVCv1 and FRExt inputs
on the same build. The two timing controls compare Mediana
before and after on complete Annex B inputs and write native frame hashes.
The High control includes occasional elapsed-time outliers in both builds.

| Input | Encoded bytes | Pictures | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| MR3_TANDBERG_B | 252,570 | 300 | 79.0 ms / 79.4 ms / 22.4 MB | 75.2 ms / 75.7 ms / 22.8 MB |
| HPCALQ_BRCM_B | 2,332,978 | 300 | 649.4 ms / 658.9 ms / 26.6 MB | 650.1 ms / 663.1 ms / 26.7 MB |

[Input manifest](inputs.jsonl) · [Measurements](measurements.jsonl) ·
[Output verification](validation.jsonl) · [Per-input regression](regression.jsonl) ·
[Monochrome and frame-number-gap regression](additional-regression.jsonl) ·
[Build and run settings](metadata.json)

## Reproduction

Extract the original members from the [ITU AVCv1 archives](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/AVCv1/).
Build `ldecod` from the [JM reference source](https://vcgit.hhi.fraunhofer.de/jvet/JM)
using the archive checksum and compiler flags in the build metadata.
The JM decoder writes status files in its working directory.

```sh
taskset -c "$cpu" Mediana.OperationComparison video-corpus-yuv input.264 mediana.yuv 0
taskset -c "$cpu" ldecod -f "$jm_cfg" -p InputFile=input.264 \
  -p OutputFile=jm.yuv -p 'RefFile=""' -p Silent=1
cmp mediana.yuv jm.yuv
cmp mediana.yuv packaged.yuv
```
