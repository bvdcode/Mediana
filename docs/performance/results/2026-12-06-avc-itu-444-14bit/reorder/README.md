# H.264 output reordering and peak memory

[14-bit 4:4:4 comparison](../README.md)

The ITU `Professional_profiles/PPH444P3_2008.bits` stream declares one
reference frame and Level 5.0. Its SPS omits the VUI bitstream restrictions,
so the decoder infers an output reorder bound of 13 frames from the level
and the coded dimensions of 120 × 68 macroblocks. The reference-frame count
does not bound the display-order queue. [ITU-T H.264, Annex E](https://www.itu.int/rec/dologin_pub.asp?id=T-REC-H.264-200704-T%21Amd2%21PDF-E&lang=s&type=items#page=75)

The diagnostic variant inserts the VUI restriction at SPS bit 139,
counting the NAL header. It signals a depth of two and keeps the decoded
frame-buffer bound at 13. The picture NAL units stay byte-identical. The
diagnostic uses the same .NET 11 Native AOT comparison process for both
inputs, with three alternating pairs on logical CPUs 0 and 6 of an Intel
Core i5-12450H. Both inputs and the frame records are RAM-backed. The decoder
produces identical SHA-256 for the complete display-order output.

The coded planes use 12,533,760 bytes per picture. The shared .NET pool
rents a 16 MiB block for those planes. Live allocator capacity sampled on
frame output is 184,549,376 bytes higher at the inferred bound, exactly
the capacity of 11 additional pixel rentals.

The VUI variant is a controlled input comparison. The original stream still
uses its inferred bound.

| Input | CPU | Elapsed | Peak RSS | Live allocator capacity at output |
| --- | ---: | ---: | ---: | ---: |
| Original, inferred bound of 13 | 21.82 s | 19.91 s | 254.9 MB | 239.1 MB |
| VUI specifies a bound of two | 21.85 s | 19.75 s | 116.9 MB | 54.5 MB |

[Process measurements](measurements.jsonl) · [Input hashes and VUI values](metadata.json)
