# Native AOT x64 instruction targets for H.264

The same H.264 decoder, encoder and HLS client are published with the
default Linux x64 Native AOT target and with `IlcInstructionSet=x86-64-v3`.
The default executable's runtime probe reports Vector128 support, with
Vector256 and AVX2 disabled. The v3 target requires a processor that
implements those additional instructions. [.NET minimum instruction sets](https://learn.microsoft.com/en-us/dotnet/core/compatibility/jit/11/minimum-hardware-requirements) · [Native AOT code-generation options](https://github.com/dotnet/runtime/blob/main/src/coreclr/nativeaot/docs/optimizing.md)

All medians come from three rotated fresh processes on P cores 2 and 4.
Both targets match the source pictures decoded independently by FFmpeg.
All MPEG-TS outputs match their previously decoded transport and clocks.

| Operation | Elapsed (s), default / v3 | CPU (s), default / v3 | Peak RSS (MiB), default / v3 |
| --- | ---: | ---: | ---: |
| Film, decode | 2.71 / 2.82 | 2.77 / 2.85 | 36.62 / 36.88 |
| Film, transcode | 7.28 / 6.41 | 12.93 / 11.95 | 129.38 / 127.00 |
| 180-second chapter, decode | 20.79 / 20.82 | 20.55 / 20.28 | 37.38 / 37.38 |
| 180-second chapter, transcode | 41.09 / 40.71 | 70.05 / 68.17 | 139.75 / 142.88 |
| Scene join, decode | 3.81 / 5.85 | 3.84 / 4.56 | 34.25 / 36.12 |
| Scene join, transcode | 14.16 / 6.79 | 20.62 / 12.24 | 125.62 / 124.00 |
| Portrait, decode | 4.23 / 3.98 | 4.23 / 3.98 | 47.25 / 47.25 |
| Portrait, transcode | 5.42 / 5.65 | 8.72 / 9.27 | 144.25 / 146.12 |
| Synthetic 1080p, decode | 3.70 / 3.59 | 3.73 / 3.62 | 50.00 / 50.00 |
| Synthetic 1080p, transcode | 5.48 / 5.30 | 9.60 / 9.34 | 231.50 / 233.00 |

The lowest-contention scene-join pair uses 12.33 / 12.24 CPU s. Later
scene-join runs have different background load. In the first chapter pair,
both runs have less than 0.5 s of other CPU activity and use 70.05 / 68.17
CPU s.

Each cold HLS request writes an initialization section and a six-second
fragment. The complete playlists and 13 fragments match byte for byte,
and FFmpeg verifies the audio and video. The same 12 reordered requests
return the expected fragments and clocks.

| Operation | Elapsed (s), default / v3 | CPU (s), default / v3 | Peak RSS (MiB), default / v3 |
| --- | ---: | ---: | ---: |
| Film 1280×720 | 1.17 / 1.34 | 2.17 / 2.04 | 115.12 / 115.38 |
| Film 960×540 | 1.03 / 1.01 | 1.71 / 1.68 | 90.50 / 90.88 |
| Synthetic 1920×1080 | 2.35 / 2.03 | 3.38 / 3.31 | 191.38 / 192.12 |
| Portrait 1080×1920 | 4.95 / 5.11 | 9.28 / 9.04 | 203.88 / 214.62 |
| Portrait 540×960 | 3.24 / 3.02 | 6.05 / 5.66 | 131.38 / 129.50 |

[Configuration](metadata.json) · [Decode and transcode timings](operations.jsonl) · [HLS timings and playback](hls.jsonl)
