# Reusing a Matroska index between six-second transcodes

The benchmark uses a 536,279,049-byte Matroska file with 1920×1080 H.264 at 25 fps and AAC-LC. Both paths encode full-resolution H.264 CABAC at QP 26 and AAC-LC into MPEG-TS. Native AOT Release builds run on two physical P cores of an Intel Core i5-12450H under Linux x64.

Opening once reads 6,162,409 bytes and performs 95,948 seeks at a median of 113 ms. The open container retains 4,003,576 allocator bytes. Planning 123 intervals takes a median of 6.1 ms and reads zero bytes. Each transcode uses its own decoder, encoder and writer.

Each timing is the median of six fresh processes per mode, with the order alternating between pairs. The source bytes are bytes returned by the seekable stream. Seek counts include restoring its cursor. This excludes filesystem read-ahead and physical disk traffic.

| Request | Reopen / reuse elapsed (s) | Reuse CPU (s) | Reopen / reuse source bytes | Reopen / reuse seeks |
| --- | ---: | ---: | ---: | ---: |
| 0 | 0.79 / 0.76 | 0.88 | 6,950,498 / 788,089 | 97,452 / 1,504 |
| 1 | 4.70 / 4.27 | 5.82 | 13,790,860 / 7,628,451 | 97,452 / 1,504 |
| 2 | 3.95 / 4.31 | 5.20 | 11,174,556 / 5,012,147 | 97,456 / 1,508 |
| 100 | 3.24 / 3.60 | 4.06 | 11,992,977 / 5,830,568 | 97,498 / 1,550 |
| 1 again | 4.31 / 3.95 | 5.68 | 13,790,860 / 7,628,451 | 97,452 / 1,504 |

28 of 30 indexed requests finished within six seconds. Both slower requests occurred in the first run. Segment 2 took 6.31 s elapsed and 6.47 s CPU. Segment 100 took 13.39 s elapsed and 4.52 s CPU. Source bytes, seek counts and output hashes match the corresponding faster indexed requests.

At 600 seconds, the earliest read starts at the preceding key packet at 599.6 seconds (input byte offset 435,148,851). Packet reads remain in the requested portion and codec warmup. For every request, reopening adds exactly one index pass to the measured reads.

All 12 runs produce identical files per request, including both requests for segment 1. FFmpeg independently decodes every requested interval. Video starts follow the requested times with the MPEG-TS writer's one-second offset. Each file contains 150 video frames and AAC encoded from 288,000 input samples per channel.

[Reproduction commands](../../../../benchmarks/Mediana.ProcessingBenchmarks/README.md#repeated-indexed-intervals) · [Raw measurements and file hashes](measurements.json)
