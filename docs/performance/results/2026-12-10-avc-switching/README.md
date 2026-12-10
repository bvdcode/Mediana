# H.264 Extended-profile SP and SI decode

[Annex B comparisons](../../video-avc-annexb.md) · [AVC reports](../../reports-avc.md) ·
[AVCv1 and FRExt inventory](../2026-12-06-avc-itu/README.md)

Mediana reconstructs primary SP, secondary SP and SI slices. It combines
prediction and residuals in the transform domain using the switching
quantizer. Ordinary intra macroblocks retain their usual reconstruction.
Deblocking uses the SP/SI boundary strengths and the ordinary macroblock
quantizer. [ITU-T H.264 sections 7.4.3, 8.6 and 8.7.2.1](https://www.itu.int/rec/T-REC-H.264-202606-I/en)

## Original ITU inputs

Both 176×144 files contain one IDR picture, 360 P pictures and 39 primary
SP pictures. Mediana and JM 19.1 match byte for byte on all 800 pictures.
The archived YUV agrees on every luma plane and the first ten complete
pictures in each stream. The first SP picture introduces the chroma
difference in both modern decodes. FFmpeg 6.1.1 emits 400 pictures per file
and diverges in all three planes at that point. JM is the timed reference.
[Archive output comparison](archived-output-comparison.jsonl)

Five alternating fresh-process pairs run on logical CPU 0 of an Intel Core
i5-12450H. Both implementations decode through EOF and write native YUV.
Mediana uses Linux x64 .NET 11 Native AOT. Values are medians.

| Input | Encoded bytes | Pictures | JM CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| SP1_BT_A | 285,768 | 400 | 108.0 ms / 120.0 ms / 13.8 MB | 114.7 ms / 115.3 ms / 17.7 MB |
| sp2_bt_b | 200,443 | 400 | 128.0 ms / 128.4 ms / 13.4 MB | 127.8 ms / 128.3 ms / 17.4 MB |

## Other slice types and regression checks

Four 64×64 Annex B fixtures verify each switching mode against JM, including
SI with constrained intra prediction. Each complete eight-picture decode
matches all three planes. The public video session repeats the verification
with a short-read, forward-only source.
[Fixture hashes](generated.jsonl)

The same Native AOT build preserves the previous outputs for 198 original
AVCv1 and FRExt streams. Five alternating before-and-after pairs check normal
Extended and High pictures using native frame hashes.

| Input | Pictures | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: |
| BA3_SVA_C | 33 | 15.0 ms / 15.5 ms / 21.0 MB | 14.8 ms / 15.3 ms / 20.8 MB |
| HPCALQ_BRCM_B | 300 | 750.5 ms / 751.1 ms / 26.6 MB | 770.9 ms / 772.1 ms / 26.7 MB |

[Input manifest](inputs.jsonl) · [Measurements](measurements.jsonl) ·
[Complete output checks](validation.jsonl) · [Per-input regression](regression.jsonl) ·
[Additional regression](additional-regression.jsonl) · [Build and run settings](metadata.json)

## Reproduction

Extract the original elementary streams from the [ITU AVCv1 archives](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/AVCv1/).
Build `ldecod` and `lencod` from [JM](https://vcgit.hhi.fraunhofer.de/jvet/JM)
using the compiler flags and source checksum in the build metadata.

```sh
taskset -c "$cpu" Mediana.OperationComparison video-corpus-yuv input.h264 mediana.yuv 0
taskset -c "$cpu" ldecod -f "$jm_cfg" -p InputFile=input.h264 \
  -p OutputFile=jm.yuv -p 'RefFile=""' -p Silent=1
cmp mediana.yuv jm.yuv
```

To recreate the short fixtures, write eight planar YUV 4:2:0 pictures in
Y, Cb, Cr order. For each plane, the sample at zero-based coordinates
`(x, y)` of frame `n` is `16 + (3*x + 2*y + 9*n + 36*plane) % 224`.
Copy JM's `cfg/encoder_extended.cfg` to `encoder.cfg` in the working
directory and save the source as `source.yuv`.

```bash
common=(-p InputFile=source.yuv -p SourceWidth=64 -p SourceHeight=64
  -p FramesToBeEncoded=8 -p NumberBFrames=0 -p NumberReferenceFrames=1
  -p SearchRange=4 -p SPPicturePeriodicity=2 -p LevelIDC=20)
lencod "${common[@]}" -p SP_output=1 -p SP_output_name=target.dat \
  -p OutputFile=switching-primary.h264 -p ReconFile=primary.yuv
for mode in secondary si si-constrained; do
  si=0
  constrained=0
  if [[ "$mode" != secondary ]]; then si=1; fi
  if [[ "$mode" == si-constrained ]]; then constrained=1; fi
  lencod "${common[@]}" -p "SI_FRAMES=$si" -p "UseConstrainedIntraPred=$constrained" \
    -p SP2_FRAMES=1 -p SP2_input_name1=target.dat -p SP2_input_name2=target.dat \
    -p "OutputFile=switching-$mode.h264" -p "ReconFile=$mode.yuv"
done
```
