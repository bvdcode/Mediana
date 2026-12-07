# AV1 redundant frame headers

[AV1 decode comparisons](../../video-av1.md) · [Original OBU baseline](../2026-12-06-av1-obu/README.md)

## Argon coverage

Mediana validates redundant frame headers against the active header while
tiles remain to be decoded. The original header supplies the picture state.
The copies can differ in the number of trailing zero bytes. A change to the
header contents or the trailing marker fails validation.
[AV1 frame header semantics](https://aomediacodec.github.io/av1-spec/#general-frame-header-obu-semantics)

The complete `test12258_12326.obu` file from Argon 2.1.1 decodes to 12 native
pictures. The output changes between 10-bit monochrome and 10-bit 4:2:0,
with different picture dimensions. Mediana and standalone `aomdec` both
produce 24,528,964 identical YUV bytes and match the packaged MD5.

All 15 low-overhead inputs retain their original compressed bytes across
119 temporal units. Eleven streams match the packaged digests for all 77
pictures. `test12319_12313_12198.obu` reaches a tile entropy error in the
fourth temporal unit. The same error occurs on the earlier decoder after
removing its two redundant headers. Three streams still exceed the
decoder's operating-point or scalability support.
[Coverage, hashes and diagnostics](argon-verification.jsonl)

[Follow-up results for AV1 motion-field wraparound](../2026-12-06-av1-motion-order-hint/README.md)

## Paired decode and regression

Five pairs decode the complete Argon input to native YUV in fresh processes
on logical CPUs 2 and 4 of an Intel Core i5-12450H. Mediana uses .NET 11 Native
AOT at `48fec76f`. AOMedia `aomdec` 3.8.2 uses one decoder thread and rawvideo
output, preserving per-picture sampling. Elementary input has no container
timestamps. Times and peak RSS are medians.

| Decoder | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| `aomdec` 3.8.2 | 0.239 s | 0.239 s | 105.1 MB |
| Mediana | 1.170 s | 1.159 s | 62.9 MB |

[Measurements](measurements.jsonl) · [Byte comparisons](validation.jsonl) ·
[Commands and input hash](metadata.json)

Three additional pairs compare both Mediana builds on the complete
120-picture UVG Bosphorus low-overhead OBU input. Every native frame hash
matches. The earlier Mediana build is `a9aafda6`.

| Mediana build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Earlier | 11.490 s | 11.510 s | 68.0 MB |
| With redundant header validation | 11.472 s | 11.470 s | 68.6 MB |

[Regression timings](regression-measurements.jsonl) ·
[Frame comparisons](regression-validation.jsonl) · [Commands](regression-metadata.json)
