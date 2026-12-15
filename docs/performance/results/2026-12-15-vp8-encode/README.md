# VP8 packet encoding

[Video reports](../../reports-video.md) · [Encoder API](../../../vp8.md#encoding) · [Raw measurements](measurements.csv) · [Input hashes](inputs.csv)

On these eight sequences Mediana encoded 1.45–3.70 times as many frames
per second as SIPSorcery.VP8 at similar average YUV PSNR. Median CPU time,
peak RSS, managed allocations and total frame bytes were lower on all
eight. This experiment covers in-memory progressive I420 input and VP8
packets. File muxing, transport, display and cold startup have separate
costs.

## Matched quality

Values are **Mediana / SIPSorcery**. The reference used its default
quantizer index 32 and a 30-picture key frame interval. Mediana used the
same interval and the listed per-sequence quantizer, selected by measuring
decoded quality at multiple indices. The absolute difference in YUV PSNR
was at most 0.24 dB. PSNR measures sample error and cannot establish
perceptual equivalence. Byte counts exclude the IVF wrapper. Elapsed time
shows the median and min–max range for a complete sequence.

| Sequence | Frames | Mediana Q | YUV PSNR, dB | VP8 bytes | Elapsed, ms | Speedup |
|---|---:|---:|---:|---:|---:|---:|
| static 640×352 | 32 | 32 | 47.641 / 47.619 | 20237 / 30172 | 29.65 (29.02–33.88) / 92.18 (91.62–99.11) | 3.11× |
| photo 640×352 | 32 | 29 | 48.819 / 48.834 | 37301 / 64237 | 45.55 (44.18–46.78) / 104.16 (102.90–117.73) | 2.29× |
| pan 640×352 | 32 | 32 | 50.266 / 50.284 | 9878 / 29907 | 25.24 (24.98–26.44) / 93.50 (92.58–98.73) | 3.70× |
| noise 352×288 | 32 | 31 | 35.881 / 35.882 | 60835 / 64073 | 31.58 (31.15–40.65) / 45.82 (45.16–47.62) | 1.45× |
| chart 512×288 | 32 | 25 | 44.003 / 43.767 | 218973 / 330436 | 29.59 (29.27–32.10) / 82.23 (81.31–83.95) | 2.78× |
| hd 1280×720 | 32 | 32 | 48.658 / 48.605 | 122147 / 234179 | 174.89 (171.06–310.10) / 491.56 (484.76–550.18) | 2.81× |
| video 1280×720 | 36 | 27 | 45.101 / 44.920 | 1487940 / 1740600 | 203.53 (197.34–212.87) / 610.58 (601.90–637.31) | 3.00× |
| split 160×96 | 40 | 28 | 38.873 / 38.918 | 60104 / 89727 | 7.32 (7.20–7.76) / 13.63 (13.41–14.07) | 1.86× |

| Sequence | CPU, ms | Peak RSS, MiB | Allocations, KiB |
|---|---:|---:|---:|
| static | 29.66 / 91.64 | 51.5 / 87.7 | 29.5 / 16255.0 |
| photo | 45.56 / 103.64 | 51.6 / 87.1 | 29.5 / 16255.0 |
| pan | 25.25 / 92.96 | 51.6 / 87.8 | 29.5 / 16255.0 |
| noise | 31.60 / 45.85 | 45.4 / 59.1 | 29.5 / 7321.8 |
| chart | 29.60 / 82.20 | 47.8 / 78.5 | 33.2 / 10644.8 |
| hd | 174.93 / 489.70 | 85.3 / 212.7 | 29.5 / 66455.1 |
| video | 203.58 / 610.31 | 91.2 / 218.0 | 78.2 / 66455.5 |
| split | 7.32 / 13.64 | 41.5 / 48.8 | 36.8 / 1121.0 |

The additional SIPSorcery `EnableIntraFallback=true` runs in
[measurements.csv](measurements.csv) use the same inputs and Q32. This
option reduced the 36-frame video payload to 1,550,465 bytes at 45.076 dB
and increased its median time to 1,056.15 ms. Mediana was 2.84–7.42 times
as fast as this variant across the eight sequences.

The [encoding catalog](../../video-encoding.md#vp8-packets-static) uses
a second series with incremental SHA-256 of every packet payload included
in both timed paths. See [individual runs](measurements.jsonl) and
[validation](validation.jsonl). The hashes exclude IVF framing and match
the concatenated VP8 payloads passed to the independent decoder. The table
above uses the in-memory length sink to isolate encoder throughput.

## Reproduction

- Mediana `17a89715`, [SIPSorcery.VP8 10.0.22](https://www.nuget.org/packages/SIPSorcery.VP8/10.0.22),
  .NET 11.0.0, SDK 11.0.100, Release, Ubuntu 24.04 x64 on a shared Intel
  Core i5-12450H. One logical processor per process, Linux CPU 4,
  `DOTNET_PROCESSOR_COUNT=1`, `DOTNET_TieredCompilation=0`.
- Prepare contiguous Y, U, V planes at 8 bits per sample. Set the input
  time base to 1/30 and duration to one tick. Load all input frames in
  both processes before measurement. Use a fresh encoder per sequence.
  Mediana uses `Vp8EncoderFactory.Create`, an array-pool-backed allocator,
  `TrySend`, then `Receive` and packet disposal. SIPSorcery uses
  `VP8Codec.EncodeVideo` with I420 and a reused `ArrayBufferWriter<byte>`
  reset between pictures. Both consume every output length in memory.
- Use two full warmup sequences. Time three complete encodes per process
  for the first five rows, one for each 720p source and ten for split.
  Divide by the number of sequences. Alternate order between five fresh
  groups of processes. Use `Stopwatch`, `Process.TotalProcessorTime`,
  `GC.GetTotalAllocatedBytes(true)` and `Process.PeakWorkingSet64`.
  Peak RSS covers the process lifetime, including the input and warmup.
  Allocations cover the timed interval and do not include idle pooled capacity.
- For the two repository fixtures, use the raw
  [split input](../../../../tests/Mediana.Tests/Data/Vp8/split.yuv) and
  decode [preview-hd.mp4](../../../../tests/Mediana.Tests/Data/FrameRate/preview-hd.mp4)
  with FFmpeg 6.1.1 to I420, preserving all 36 video frames in order.
  The chart is 32 frames from `testsrc2=size=512x288:rate=30`.
- The five camera-based inputs share one 1280×720 source. The exact
  source is external. The HD input is the first 32 frames. Photo uses
  `scale=640:352`, static repeats the first scaled frame, pan crops the
  first HD frame at `x=2*n:y=n` with `exact=1`, and noise uses
  `scale=352:288,noise=alls=14:allf=t+u:all_seed=6911`.
  Input hashes identify the exact uncompressed sequences. The workloads
  represent several transforms of one recording.

## Validation and profiling

Decode every output outside the timed section, compare byte counts with
the original I420 stream and use the FFmpeg `psnr` filter on all frames.
The eight shared inputs contain 268 pictures. Another 12 pictures use
341×195 with rounded-up chroma planes. The reference encoder requires
multiples of 16, so the odd case is a Mediana-only correctness check.
For all 280 Mediana pictures, the FFmpeg 6.1.1 VP8 decoder, libvpx 1.14.0
and Mediana reconstructed the same visible samples. Frame count, VP8 byte
count and decoded hashes matched on .NET 11 JIT, JIT with hardware
intrinsics disabled and Linux x64 Native AOT. The
[round-trip tests](../../../../tests/Mediana.Tests/Vp8EncoderTests.cs)
also cover RTP fragmentation, timestamps, requested key frames and reset.
Both independent decoders matched all visible samples for two further
Native AOT runs of the same nine inputs, one at Q0 with all key frames
and one at Q127 with only the first frame independently coded.

In the initial implementation (`02f8d3ca`), sampled CPU time attributed
37.8% of the photo run to quantization. On noise the arithmetic and
coefficient writers together accounted for 38.2%. A paired AVX2 transform
and shorter token paths (`96f3378d`) preserved the complete encoded bytes
on seven sequences. A preliminary Q32 run on HD went from 341 to 175 ms
per sequence. A wider quantization zero bin then reduced isolated residual
tokens. On noise the first Q32 version used 320,737 bytes at 36.161 dB
and the final Q32 version used 54,667 bytes at 35.855 dB. The matched
quality comparison above uses Q31 on noise.
