# Representative performance comparisons

The [format catalog](../formats/README.md) tracks variants and implementation.
This register tracks useful operations: an ordinary file and a difficult or long
file where they exercise different costs. It deliberately avoids a benchmark for
every extension, profile and parameter combination.

Each row names the comparison implementation. The two result columns report **CPU
time / elapsed time / peak RSS** for the same workload. CPU time is user plus
system time. Peak RSS is maximum resident process memory in decimal MB.
The linked reports identify the versions, source revisions, options and output checks.

Elapsed Δ and CPU Δ are `100 × (Mediana − reference) / reference`, calculated
from the unrounded measurements. Negative values mean lower elapsed time or CPU
use. Positive values mean higher elapsed time or CPU use. The raw medians in
[results.csv](results.csv) can be used to aggregate either metric.

The [December whole-file comparison](results/2026-12-01-refresh/README.md)
repeats 32 workloads with Mediana `9e51f1fb`. The two
[short December H.264 runs](results/2026-12-01-h264/README.md) use `47003aa3`.
The [cold HLS runs](results/2026-12-01-hls/README.md) use `7f447bdb` and
include a separate 1080×1920 result from two retained pairs. These reports
use an Intel Core i5-12450H with Ubuntu 24.04 x64 and .NET 11. Use the report,
revision and CPU affinity to group rows when calculating an average.

- [Main comparison table](#workloads)
- [Additional benchmark reports](#additional-benchmark-reports)
- [Measurement contract](#measurement-contract)

## Workloads

<!-- comparisons:start -->

| Case | Operation / representative workload | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="avc-decode-december"></a>`avc-decode-december` | decode: December 1: decode and hash all 360 frames at 720p12 | ordinary | FFmpeg 6.1.1 | Intel Core i5-12450H | 2,409 ms / 2,410 ms / 80 MB | 1,986 ms / 1,986 ms / 35 MB | -17.6% | -17.6% | [Measurements](results/2026-12-01-h264/README.md) · All 360 YUV frame hashes match |
| <a id="avc-cabac-encode-december"></a>`avc-cabac-encode-december` | encode: December 1: encode 72 frames at 720p12 to Main/CABAC and MPEG-TS at QP26 | ordinary | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 386 ms / 397 ms / 81 MB | 978 ms / 979 ms / 25 MB | +146.3% | +153.3% | [Measurements](results/2026-12-01-h264/README.md) · 72 frames. Mediana 1804269 bytes and 48.29 dB PSNR. libx264 1534120 bytes and 47.77 dB PSNR |
| <a id="hls-cold-transcode-scaled-720p"></a>`hls-cold-transcode-scaled-720p` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with Fast CABAC. Synthetic, scaled to 1280×720 at 24 fps | ordinary | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 3,298 ms / 1,834 ms / 195 MB | 3,692 ms / 2,020 ms / 82 MB | +10.1% | +11.9% | [Measurements](results/2026-12-01-hls/README.md) · 144 frames, PSNR -0.133 dB, AVC payload +14.7% |
| <a id="hls-cold-transcode-native-1080p"></a>`hls-cold-transcode-native-1080p` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with Fast CABAC. Synthetic, native 1920×1080 at 24 fps | ordinary | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 4,841 ms / 2,627 ms / 311 MB | 4,294 ms / 2,543 ms / 97 MB | -3.2% | -11.3% | [Measurements](results/2026-12-01-hls/README.md) · 144 frames, PSNR -0.152 dB, AVC payload +10.4% |
| <a id="hls-cold-transcode-camera-720p"></a>`hls-cold-transcode-camera-720p` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with Fast CABAC. Landscape recording, 1280×720 at 30 fps | ordinary | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 4,976 ms / 2,702 ms / 178 MB | 4,841 ms / 2,667 ms / 84 MB | -1.3% | -2.7% | [Measurements](results/2026-12-01-hls/README.md) · 180 frames, PSNR +0.193 dB, AVC payload -14.9% |
| <a id="hls-cold-transcode-cuts-1080p"></a>`hls-cold-transcode-cuts-1080p` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with Fast CABAC. Landscape recording with cuts, 1920×1080 at 30 fps | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 7,927 ms / 4,298 ms / 304 MB | 7,596 ms / 4,471 ms / 98 MB | +4.0% | -4.2% | [Measurements](results/2026-12-01-hls/README.md) · 180 frames, PSNR +0.167 dB, AVC payload -9.5% |
| <a id="hls-cold-transcode-portrait-720p"></a>`hls-cold-transcode-portrait-720p` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with Fast CABAC. Portrait recording, 720×1280 at 30 fps | ordinary | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 3,104 ms / 1,809 ms / 187 MB | 3,372 ms / 1,879 ms / 141 MB | +3.8% | +8.6% | [Measurements](results/2026-12-01-hls/README.md) · 180 frames, PSNR -0.171 dB, AVC payload +14.8% |
| <a id="hls-cold-transcode-portrait-1080p-ecores"></a>`hls-cold-transcode-portrait-1080p-ecores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with Fast CABAC. Phone recording, native 1080×1920 at 30 fps on two E cores | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 12,750 ms / 6,657 ms / 319 MB | 13,070 ms / 7,094 ms / 159 MB | +6.6% | +2.5% | [Measurements](results/2026-12-02-hls-chroma/README.md) · 180 frames; PSNR +0.183 dB, AVC payload -13.9% |
| <a id="hls-cold-transcode-portrait-scaled-720p-pcores"></a>`hls-cold-transcode-portrait-scaled-720p-pcores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with Fast CABAC and scaling. Phone recording, 1080×1920 to 720×1280 at 30 fps on two P cores | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 5,180 ms / 3,112 ms / 206 MB | 7,180 ms / 5,115 ms / 67 MB | +64.3% | +38.6% | [Measurements](results/2026-12-02-hls-chroma/README.md) · 180 frames; PSNR -0.013 dB, AVC payload -12.0% |
| <a id="hls-cold-transcode-indexed-portrait-1080p-pcores"></a>`hls-cold-transcode-indexed-portrait-1080p-pcores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with indexed closed GOPs and Fast CABAC. Phone, native 1080×1920 at 30 fps on two P cores | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 8,480 ms / 4,767 ms / 319 MB | 9,770 ms / 5,197 ms / 158 MB | +9.0% | +15.2% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR +0.183 dB, AVC payload -13.9% |
| <a id="hls-cold-transcode-indexed-portrait-1080p-ecores"></a>`hls-cold-transcode-indexed-portrait-1080p-ecores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with indexed closed GOPs and Fast CABAC. Phone, native 1080×1920 at 30 fps on E cores 8 and 9 | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 12,610 ms / 6,633 ms / 319 MB | 13,380 ms / 7,118 ms / 158 MB | +7.3% | +6.1% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR +0.183 dB, AVC payload -13.9% |
| <a id="hls-cold-transcode-indexed-portrait-zero-range-1080p-ecores"></a>`hls-cold-transcode-indexed-portrait-zero-range-1080p-ecores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with indexed closed GOPs and Fast CABAC. Phone, native 1080×1920 at 30 fps on E cores 10 and 11, zero-pixel motion search range | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 12,390 ms / 7,706 ms / 316 MB | 10,790 ms / 5,526 ms / 134 MB | -28.3% | -12.9% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR +0.063 dB, AVC payload +4.5% |
| <a id="hls-cold-transcode-indexed-portrait-integer-1080p-ecores"></a>`hls-cold-transcode-indexed-portrait-integer-1080p-ecores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with indexed closed GOPs and Fast CABAC. Phone, native 1080×1920 at 30 fps on E cores 10 and 11, full-pixel luma motion search | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 13,120 ms / 6,885 ms / 318 MB | 12,120 ms / 6,368 ms / 160 MB | -7.5% | -7.6% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR +0.094 dB, AVC payload -12.9% |
| <a id="hls-cold-transcode-indexed-portrait-integer-scaled-720p-ecores"></a>`hls-cold-transcode-indexed-portrait-integer-scaled-720p-ecores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with indexed closed GOPs and Fast CABAC. Phone, 1080×1920 to 720×1280 at 30 fps on E cores 10 and 11, full-pixel luma motion search | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 7,690 ms / 4,183 ms / 205 MB | 8,710 ms / 4,408 ms / 130 MB | +5.4% | +13.3% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR -0.160 dB, AVC payload -8.1% |
| <a id="hls-cold-transcode-indexed-portrait-integer-compact-1080p-ecores"></a>`hls-cold-transcode-indexed-portrait-integer-compact-1080p-ecores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with indexed closed GOPs and Fast CABAC. Phone, native 1080×1920 at 30 fps on E cores 8 and 9, full-pixel luma search without fractional reference planes | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 12,750 ms / 6,666 ms / 315 MB | 10,850 ms / 5,557 ms / 142 MB | -16.6% | -14.9% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR +0.094 dB, AVC payload -12.9% |
| <a id="hls-cold-transcode-indexed-portrait-integer-compact-scaled-720p-ecores"></a>`hls-cold-transcode-indexed-portrait-integer-compact-scaled-720p-ecores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with indexed closed GOPs and Fast CABAC. Phone, 1080×1920 to 720×1280 at 30 fps on E cores 8 and 9, full-pixel luma search without fractional reference planes | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 7,470 ms / 3,990 ms / 205 MB | 8,510 ms / 4,400 ms / 121 MB | +10.3% | +13.9% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR -0.160 dB, AVC payload -8.1% |
| <a id="hls-cold-transcode-indexed-portrait-scaled-720p-ecores"></a>`hls-cold-transcode-indexed-portrait-scaled-720p-ecores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with indexed closed GOPs and Fast CABAC. Phone, 1080×1920 to 720×1280 at 30 fps on E cores 8 and 9 | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 6,960 ms / 3,739 ms / 206 MB | 8,490 ms / 4,400 ms / 125 MB | +17.7% | +22.0% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR -0.013 dB, AVC payload -12.0% |
| <a id="hls-cold-transcode-indexed-portrait-scaled-720p-pcores"></a>`hls-cold-transcode-indexed-portrait-scaled-720p-pcores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS with indexed closed GOPs and Fast CABAC. Phone, 1080×1920 to 720×1280 at 30 fps on two P cores | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 4,870 ms / 2,886 ms / 206 MB | 6,840 ms / 3,688 ms / 125 MB | +27.8% | +40.5% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR -0.013 dB, AVC payload -12.0% |
| <a id="heic-photo-12mp"></a>`heic-photo-12mp` | decode: 12 MP real photograph to source-color RGBA8 (no ICC transform); nearest-neighbor chroma | ordinary | libheif + libde265 | Intel Core i5-12450H | 635 ms / 576 ms / 77 MB | 1,167 ms / 686 ms / 68 MB | +19.0% | +83.7% | [Measurements](results/2026-12-01-refresh/README.md) · Source-color RGBA8 max error 1, RMSE 0.140 |
| <a id="heic-photo-200mp"></a>`heic-photo-200mp` | decode: 199.76 MP real tiled photograph to source-color RGBA8 (no ICC transform); nearest-neighbor chroma | heavy | libheif + libde265 | Intel Core i5-12450H | 6,127 ms / 4,985 ms / 1127 MB | 11,485 ms / 6,055 ms / 875 MB | +21.5% | +87.4% | [Measurements](results/2026-12-01-refresh/README.md) · Source-color RGBA8 max error 1, RMSE 0.132 |
| <a id="heic-preview"></a>`heic-preview` | decode: Real ICC-profiled photograph to full-size PNG | ordinary | libheif + libde265 / heif-convert | Intel Core i5-12450H | 2,925 ms / 2,852 ms / 65 MB | 2,335 ms / 1,694 ms / 136 MB | -40.6% | -20.2% | [Measurements](results/2026-12-01-refresh/README.md) · ICC-normalized RGBA8 RMSE 1.534, max error 64. Timed color and chroma policies differ |
| <a id="jpeg-photo"></a>`jpeg-photo` | decode: 2560-square baseline JPEG photograph to PNG | ordinary | libjpeg-turbo 3.2.0 / Pillow 13.0.0 | Intel Core i5-12450H | 1,657 ms / 1,691 ms / 74 MB | 953 ms / 1,001 ms / 64 MB | -40.8% | -42.5% | [Measurements](results/2026-12-01-refresh/README.md) · 2560×2560 RGBA8 RMSE 0.239, max error 3 |
| <a id="jpeg-photo-progressive"></a>`jpeg-photo-progressive` | decode: 2560-square progressive JPEG photograph to PNG | ordinary | libjpeg-turbo 3.2.0 / Pillow 13.0.0 | Intel Core i5-12450H | 1,697 ms / 1,698 ms / 75 MB | 1,007 ms / 994 ms / 77 MB | -41.5% | -40.7% | [Measurements](results/2026-12-01-refresh/README.md) · 2560×2560 RGBA8 RMSE 0.239, max error 3 |
| <a id="png-large"></a>`png-large` | decode: 2560-square noninterlaced RGBA photograph to PNG | heavy | FFmpeg | Intel Core i5-12450H | 1,105 ms / 1,108 ms / 130 MB | 707 ms / 692 ms / 63 MB | -37.6% | -36.1% | [Measurements](results/2026-12-01-refresh/README.md) · All RGBA bytes match |
| <a id="webp-still"></a>`webp-still` | decode: 2560-square lossy VP8 photograph to PNG | ordinary | libwebp 1.6.0 / Pillow | Intel Core i5-12450H | 1,501 ms / 1,514 ms / 128 MB | 722 ms / 752 ms / 63 MB | -50.3% | -51.9% | [Measurements](results/2026-12-01-refresh/README.md) · 2560×2560 RGBA8 RMSE 0.059, max error 1 |
| <a id="webp-still-lossless"></a>`webp-still-lossless` | decode: 2560-square lossless VP8L photograph with alpha to PNG | ordinary | libwebp 1.6.0 / Pillow | Intel Core i5-12450H | 1,773 ms / 1,774 ms / 143 MB | 759 ms / 756 ms / 60 MB | -57.4% | -57.2% | [Measurements](results/2026-12-01-refresh/README.md) · All RGBA bytes match |
| <a id="webp-animation"></a>`webp-animation` | decode: All 177 composited RGBA frames of a 512-square lossless animation | heavy | libwebp 1.3.2 | Intel Core i5-12450H | 105 ms / 106 ms / 7 MB | 344 ms / 292 ms / 29 MB | +176.4% | +227.2% | [Measurements](results/2026-12-01-refresh/README.md) · All 177 composited RGBA frames match |
| <a id="webp-encode"></a>`webp-encode` | encode: 2560-square photograph with alpha to lossless WebP | ordinary | libwebp 1.3.2 / cwebp | Intel Core i5-12450H | 3,950 ms / 3,951 ms / 212 MB | 627 ms / 626 ms / 130 MB | -84.2% | -84.1% | [Measurements](results/2026-12-01-refresh/README.md) · Both lossless outputs decode exactly to their source. Encoded sizes differ |
| <a id="webp-encode-lossy"></a>`webp-encode-lossy` | encode: 2560-square photograph with alpha to lossy WebP; quality setting 75; source error and size measured | ordinary | libwebp 1.3.2 / cwebp | Intel Core i5-12450H | 842 ms / 760 ms / 145 MB | 745 ms / 744 ms / 93 MB | -2.1% | -11.6% | [Measurements](results/2026-12-01-refresh/README.md) · Source RGBA RMSE 4.753 reference / 4.361 Mediana. Encoded sizes differ |
| <a id="raster-pages"></a>`raster-pages` | decode: Complete single-page 2560-square RGB LZW TIFF to PNG | ordinary | FFmpeg | Intel Core i5-12450H | 685 ms / 686 ms / 121 MB | 683 ms / 670 ms / 69 MB | -2.4% | -0.3% | [Measurements](results/2026-12-01-refresh/README.md) · All RGBA bytes match |
| <a id="jp2-scan"></a>`jp2-scan` | decode: 2560-square 8-bit reversible JP2 photograph with 512-square tiles | heavy | OpenJPEG 2.5.0 | Intel Core i5-12450H | 5,480 ms / 5,481 ms / 89 MB | 6,441 ms / 6,429 ms / 339 MB | +17.3% | +17.5% | [Measurements](results/2026-12-01-refresh/README.md) · All RGBA bytes match |
| <a id="jbig2-scan"></a>`jbig2-scan` | process: Complete 2048x3072 monochrome MMR text/rule page to PNG | heavy | jbig2dec 0.20 | Intel Core i5-12450H | 13 ms / 14 ms / 4 MB | 21 ms / 25 ms / 26 MB | +79.9% | +67.8% | [Measurements](results/2026-12-01-jbig2/README.md) · All RGBA bytes match |
| <a id="flac-track"></a>`flac-track` | decode: Complete 596-second stereo film soundtrack to PCM16 WAVE | ordinary | FFmpeg | Intel Core i5-12450H | 823 ms / 846 ms / 56 MB | 3,011 ms / 3,056 ms / 29 MB | +261.1% | +266.1% | [Measurements](results/2026-12-01-refresh/README.md) · All 57,262,080 PCM16 samples match |
| <a id="flac-sustained"></a>`flac-sustained` | decode: Complete 10-minute stereo stress stream to PCM16 WAVE | heavy | FFmpeg | Intel Core i5-12450H | 775 ms / 889 ms / 56 MB | 1,959 ms / 2,110 ms / 29 MB | +137.2% | +152.7% | [Measurements](results/2026-12-01-refresh/README.md) · All 57,600,000 PCM16 samples match |
| <a id="mp3-long"></a>`mp3-long` | decode: Complete 2460.096-second 48 kHz stereo MP3 CBR film soundtrack to PCM16 WAVE | heavy | FFmpeg | Intel Core i5-12450H | 8,274 ms / 8,345 ms / 57 MB | 17,908 ms / 16,466 ms / 30 MB | +97.3% | +116.4% | [Measurements](results/2026-12-01-refresh/README.md) · All 236,169,216 PCM16 samples compared. RMSE 0.017, max error 1 |
| <a id="aac-multichannel"></a>`aac-multichannel` | decode: Complete 596-second AAC-LC 5.1 soundtrack in M4A to PCM16 WAVE | heavy | FFmpeg | Intel Core i5-12450H | 1,439 ms / 1,709 ms / 59 MB | 4,103 ms / 4,081 ms / 31 MB | +138.8% | +185.1% | [Measurements](results/2026-12-01-refresh/README.md) · PCM16 RMSE 24.194, max error 11,291. Equal sample counts |
| <a id="audio-resample"></a>`audio-resample` | process: Complete 2460.096-second stereo CBR MP3; mono downmix and 48-to-16 kHz resampling | heavy | FFmpeg / libswresample | Intel Core i5-12450H | 7,254 ms / 6,959 ms / 57 MB | 52,878 ms / 51,103 ms / 30 MB | +634.3% | +628.9% | [Measurements](results/2026-12-01-refresh/README.md) · All 39,361,536 PCM16 samples compared. RMSE 5.465, max error 609 |
| <a id="avc-decode-30m"></a>`avc-decode-30m` | decode: All 43201 frames of a 30-minute 720p video; native YUV decoding plus per-frame SHA-256 | heavy | FFmpeg | Intel Core i5-12450H | 293,332 ms / 229,978 ms / 103 MB | 357,905 ms / 361,209 ms / 96 MB | +57.1% | +22.0% | [Measurements](results/2026-12-01-refresh/README.md) · All 43,201 YUV frame hashes match. Frame timestamps differ |
| <a id="avc-transcode-30m"></a>`avc-transcode-30m` | encode: Complete 30-minute 720p24 video-only Baseline/CAVLC transcode; 10 Mbit/s target | heavy | FFmpeg / libx264 | Intel Core i5-12450H | 497,788 ms / 291,447 ms / 145 MB | 1,023,310 ms / 793,794 ms / 70 MB | +172.4% | +105.6% | [Measurements](results/2026-12-01-sustained-avc/README.md) · 43,201 frames; source PSNR 48.89 dB reference / 45.34 dB Mediana |
| <a id="avc-transcode-30m-spatial"></a>`avc-transcode-30m-spatial` | encode: Complete 30-minute 720p24 video-only Baseline/CAVLC transcode with spatial P-macroblock analysis; 10 Mbit/s target | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 472,584 ms / 275,554 ms / 146 MB | 879,486 ms / 670,304 ms / 58 MB | +143.3% | +86.1% | [Measurements](results/2026-12-01-sustained-avc/README.md) · 43,201 frames; source PSNR 48.89 dB reference / 47.17 dB Mediana |
| <a id="avc-transcode-30m-integer-motion"></a>`avc-transcode-30m-integer-motion` | encode: Complete 30-minute 720p24 video-only Baseline/CAVLC transcode with integer motion refinement limits; 10 Mbit/s target | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 505,480 ms / 312,746 ms / 145 MB | 810,460 ms / 613,227 ms / 58 MB | +96.1% | +60.3% | [Measurements](results/2026-12-01-sustained-avc/README.md) · 43,201 frames; source PSNR 48.89 dB reference / 47.09 dB Mediana |
| <a id="avc-transcode-30m-residual-mask"></a>`avc-transcode-30m-residual-mask` | encode: Complete 30-minute 720p24 video-only Baseline/CAVLC transcode with residual masks; 10 Mbit/s target | heavy | FFmpeg 6.1.1 / libx264 veryfast | — | — | — | — | — | [Related measurements](results/2026-12-01-sustained-avc/README.md); target run open |
| <a id="avc-fast-cabac-transcode-30m"></a>`avc-fast-cabac-transcode-30m` | encode: Complete 30-minute 720p24 video-only Fast CABAC transcode with independent GOPs and comparable decoded PSNR | heavy | FFmpeg / libx264 veryfast | Intel Core i5-12450H | 584,799 ms / 348,735 ms / 182 MB | 984,590 ms / 519,162 ms / 173 MB | +48.9% | +68.4% | [Measurements](results/2026-12-01-sustained-avc/README.md) · 43,201 frames; PSNR 45.40 dB each; SSIM 0.9878 Mediana / 0.9910 reference; TS +34.5% |
| <a id="remux-hls"></a>`remux-hls` | write: Complete 30-minute AVC/AAC MP4 to MPEG-TS stream copy | heavy | FFmpeg | Intel Core i5-12450H | 1,935 ms / 1,770 ms / 67 MB | 2,047 ms / 1,518 ms / 34 MB | -14.2% | +5.8% | [Measurements](results/2026-12-01-refresh/README.md) · All 43,201 decoded frames and copied AAC access units match the source |
| <a id="hls-segment-30m"></a>`hls-segment-30m` | write: Complete 30-minute AVC/AAC VOD segmentation; playlist and every MPEG-TS segment | heavy | FFmpeg | Intel Core i5-12450H | 2,194 ms / 1,577 ms / 91 MB | 2,411 ms / 1,811 ms / 36 MB | +14.9% | +9.9% | [Measurements](results/2026-12-01-refresh/README.md) · All 43,201 decoded frames and copied AAC access units match the source |
| <a id="pdf-page"></a>`pdf-page` | render: Letter page with Core14 text and 540 vector rectangles at 96 DPI | ordinary | Poppler 26.05.0 | Intel Core i5-12450H | 52 ms / 53 ms / 16 MB | 92 ms / 79 ms / 112 MB | +51.0% | +75.8% | [Measurements](results/2026-12-01-refresh/README.md) · 816×1056 RGBA8 RMSE 12.936, max error 255 |
| <a id="pdf-scan"></a>`pdf-scan` | render: Letter page containing a 2560-square JPEG and grayscale soft mask at 96 DPI | heavy | Poppler 26.05.0 | Intel Core i5-12450H | 471 ms / 482 ms / 16 MB | 853 ms / 840 ms / 176 MB | +74.4% | +81.0% | [Measurements](results/2026-12-01-refresh/README.md) · 816×1056 RGBA8 RMSE 10.190, max error 242 |
| <a id="svg-scene"></a>`svg-scene` | render: 2560-square scene; 180 gradient circles plus clipping and Gaussian blur | heavy | librsvg 2.58.0 | Intel Core i5-12450H | 1,588 ms / 1,582 ms / 179 MB | 9,495 ms / 9,169 ms / 1072 MB | +479.6% | +497.9% | [Measurements](results/2026-12-01-refresh/README.md) · 2560×2560 RGBA8 RMSE 0.896, max error 76 |
| <a id="tgs-animation"></a>`tgs-animation` | render: All 180 frames of a 512-square 44-layer sticker; supersampling 1 | heavy | rlottie ea06d2f | Intel Core i5-12450H | 492 ms / 510 ms / 10 MB | 1,540 ms / 1,547 ms / 37 MB | +203.4% | +212.8% | [Measurements](results/2026-12-01-refresh/README.md) · All 180 RGBA frames compared. RMSE 11.438 |
| <a id="word-page"></a>`word-page` | render: First Letter page; paragraphs/table/photo/footer using installed DejaVu Sans at 96 DPI | ordinary | LibreOfficeDev 26.8 alpha0 | Intel Core i5-12450H | 424 ms / 489 ms / 241 MB | 265 ms / 266 ms / 124 MB | -45.5% | -37.5% | [Measurements](results/2026-12-01-refresh/README.md) · 816×1056 RGBA8 RMSE 43.807, max error 255 |
| <a id="presentation-slide"></a>`presentation-slide` | render: 960x540 slide; inherited title layout plus photo and themed chart shapes | ordinary | LibreOfficeDev 26.8 alpha0 | Intel Core i5-12450H | 538 ms / 605 ms / 204 MB | 303 ms / 303 ms / 122 MB | -50.0% | -43.7% | [Measurements](results/2026-12-01-refresh/README.md) · 960×540 RGBA8 RMSE 13.824, max error 255 |
| <a id="spreadsheet-read"></a>`spreadsheet-read` | read: All 400000 numeric XLSX cells including 80000 cached formulas; LE binary64 export | heavy | ExcelDataReader 3.9.0 / .NET 11 JIT | Intel Core i5-12450H | 596 ms / 622 ms / 50 MB | 364 ms / 362 ms / 21 MB | -41.8% | -38.8% | [Measurements](results/2026-12-01-refresh/README.md) · All 400,000 binary64 values match. JIT reference and Native AOT Mediana |
| <a id="mesh-preview"></a>`mesh-preview` | render: Complete 28-mesh dog.3mf model to 512-square RGBA; warmed JIT operation mean and lifetime RSS | heavy | Render.NET `8d2a437` / .NET 11 JIT | Intel Core i5-12450H | 870 ms / 665 ms / 184 MB | 718 ms / 568 ms / 216 MB | -14.7% | -17.5% | [Measurements](results/2026-12-01-refresh/README.md) · All RGBA bytes match. Warmed JIT operation mean and process lifetime peak RSS |
| <a id="ogg-index"></a>`ogg-index` | read: Complete 1800-second Ogg Opus scan and all encoded payload bytes | heavy | FFmpeg | Intel Core i5-12450H | 575 ms / 400 ms / 55 MB | 270 ms / 155 ms / 22 MB | -61.2% | -53.1% | [Measurements](results/2026-12-01-refresh/README.md) · All 14,387,962 encoded payload bytes match |
| <a id="hls-cold-transcode-portrait-fullpixel-1080x1920-ecores"></a>`hls-cold-transcode-portrait-fullpixel-1080x1920-ecores` | process: Cold 6 s portrait AVC/AAC MP4 to fMP4 HLS at 1080×1920, 30 fps and three indexed GOPs. Full-pixel and fractional search in the same build on E cores 8 and 9 | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 12,140 ms / 6,334 ms / 318 MB | 11,280 ms / 5,805 ms / 142 MB | -8.4% | -7.1% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR +0.094 dB, AVC payload -12.9% |
| <a id="hls-cold-transcode-portrait-fullpixel-720x1280-ecores"></a>`hls-cold-transcode-portrait-fullpixel-720x1280-ecores` | process: Cold 6 s portrait AVC/AAC MP4 to fMP4 HLS at 720×1280, 30 fps and three indexed GOPs. Full-pixel and fractional search in the same build on E cores 8 and 9 | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 7,760 ms / 4,164 ms / 205 MB | 8,710 ms / 4,590 ms / 123 MB | +10.2% | +12.2% | [Measurements](results/2026-12-02-hls-indexed/README.md) · 180 frames; PSNR -0.160 dB, AVC payload -8.1% |
| <a id="hls-cold-transcode-portrait-adaptive-b-1080x1920-ecores"></a>`hls-cold-transcode-portrait-adaptive-b-1080x1920-ecores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS at 1080×1920, 30 fps, three indexed GOPs and adaptive B-picture transforms on E cores 10 and 11 | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 14,790 ms / 11,161 ms / 315 MB | 13,380 ms / 7,164 ms / 182 MB | -35.8% | -9.5% | [Measurements](results/2026-12-02-h264-adaptive-b/README.md) · 180 frames; PSNR -0.017 dB, AVC payload +13.6% |
| <a id="hls-cold-transcode-portrait-adaptive-b-720x1280-ecores"></a>`hls-cold-transcode-portrait-adaptive-b-720x1280-ecores` | process: Cold 6 s AVC/AAC MP4 to fMP4 HLS at 720×1280, 30 fps, three indexed GOPs and adaptive B-picture transforms on E cores 10 and 11 | heavy | FFmpeg 6.1.1 / libx264 veryfast | Intel Core i5-12450H | 8,570 ms / 5,181 ms / 204 MB | 9,890 ms / 5,538 ms / 140 MB | +6.9% | +15.4% | [Measurements](results/2026-12-02-h264-adaptive-b/README.md) · 180 frames; PSNR -0.255 dB, AVC payload +17.8% |
| <a id="hls-cavlc-grouped-decode-1280x720"></a>`hls-cavlc-grouped-decode-1280x720` | process: Cold six-second CAVLC AVC/AAC MP4 to fMP4 HLS at 1280×720, 24 pictures/s, grouped CAVLC decoding on E cores 10 and 11 | ordinary | Mediana before grouped CAVLC skips | Intel Core i5-12450H | 3,450 ms / 1,890 ms / 97 MB | 3,410 ms / 1,820 ms / 98 MB | -3.7% | -1.2% | [Measurements](results/2026-12-02-h264-cavlc-skip/README.md) · Byte-identical output with 144 video frames and 283 AAC packets |
| <a id="hls-cavlc-grouped-decode-960x540"></a>`hls-cavlc-grouped-decode-960x540` | process: Cold six-second CAVLC AVC/AAC MP4 to fMP4 HLS at 960×540, 24 pictures/s, grouped CAVLC decoding on E cores 10 and 11 | ordinary | Mediana before grouped CAVLC skips | Intel Core i5-12450H | 3,080 ms / 1,710 ms / 82 MB | 2,940 ms / 1,650 ms / 82 MB | -3.5% | -4.5% | [Measurements](results/2026-12-02-h264-cavlc-skip/README.md) · Byte-identical output with 144 video frames and 283 AAC packets |
| <a id="hls-b-deblocking-1280x720"></a>`hls-b-deblocking-1280x720` | process: Cold six-second AVC/AAC MP4 to fMP4 HLS at 1280×720, 24 pictures/s, B-picture deblocking on E cores 10 and 11 | ordinary | Mediana before B-picture deblocking | Intel Core i5-12450H | 2,860 ms / 1,500 ms / 97 MB | 2,890 ms / 1,570 ms / 97 MB | +4.7% | +1.0% | [Measurements](results/2026-12-02-h264-b-deblocking/README.md) · Identical package size and clock, PSNR +0.058 dB, SSIM +0.000305 |
| <a id="hls-b-deblocking-960x540"></a>`hls-b-deblocking-960x540` | process: Cold six-second AVC/AAC MP4 to fMP4 HLS at 960×540, 24 pictures/s, B-picture deblocking on E cores 10 and 11 | ordinary | Mediana before B-picture deblocking | Intel Core i5-12450H | 2,140 ms / 1,200 ms / 81 MB | 2,250 ms / 1,190 ms / 82 MB | -0.8% | +5.1% | [Measurements](results/2026-12-02-h264-b-deblocking/README.md) · Identical package size and clock, PSNR +0.056 dB, SSIM +0.000316 |

<!-- comparisons:end -->

## Additional benchmark reports

| Workload | Compared with | Results |
| --- | --- | --- |
| H.264 CABAC decode, 180 seconds and 4,323 YUV frames | FFmpeg 6.1.1 | [CPU, elapsed time, peak RSS and frame hashes](../h264-cabac-performance.md#sustained-external-decoder-comparison) |
| H.264 CABAC encode, 720p and 1080p across 12 clips | FFmpeg 6.1.1 with libx264 `veryfast`, at matched video payload size | [CPU, elapsed time, peak RSS, output size, PSNR and SSIM](results/2026-12-01-h264-matrix/README.md) |
| H.264 Fast/CABAC encode at measured PSNR points | FFmpeg 6.1.1 with libx264 Main/CABAC and default `veryfast` | [CPU, elapsed time, peak RSS, output size and PSNR](results/2026-12-01-cabac/README.md) |
| Complete VP8, VP9, Theora and MPEG-4 Visual decode | FFmpeg 6.1.1 single-thread software decode | [CPU, elapsed time, peak RSS and output checks for 12 inputs](results/2026-12-01-video-codecs/README.md) |
| HEVC motion-field storage and AV1 reconstruction kernels | Mediana builds before and after codec changes | [HEVC decode allocations](../hevc-decoding.md) · [AV1 kernel timings](../av1-sample-precision.md) |
| On-demand HLS and MJPEG decode | Mediana builds and buffer configurations | [HLS interval requests](../hls-on-demand.md#encoding-aac-audio) · [MJPEG decoding and pooling](../mjpeg.md#complete-decode-performance) |
| MP3 encoding, two 30-second stereo inputs at 192 kbit/s | FFmpeg 6.1.1 with libmp3lame | [CPU, elapsed time, peak RSS, size and SNR](results/2026-12-01-mp3/README.md) |
| AAC-LC encoding on ten audio inputs | 3GPP TS 26.410 reference AAC core | [Actual bitrate and decoded SNR](../aac-reference-comparison.md#numeric-results) |
| Drawing, 111 text, table and vector workloads | ImageSharp 4.1.3, ImageSharp.Drawing 3.1.3 and Fonts 3.2.0 | [CPU, elapsed time, managed allocations and peak RSS](../../benchmarks/Mediana.DrawingComparison/results/2026-12-01/README.md) |
| SVG and TGS preview rendering | Mediana builds before and after drawing and Gaussian filter changes | [SVG and TGS](../../benchmarks/Mediana.VectorBenchmarks/RESULTS.md) · [Gaussian filters](../../benchmarks/Mediana.VectorBenchmarks/GAUSSIAN-RESULTS.md) |
| 3D rendering of six STL, OBJ and 3MF models | Render.NET at `8d2a437` | [CPU, elapsed time, managed allocations, peak RSS and identical RGBA output](results/2026-12-01-refresh/README.md#mesh-rendering-vs-rendernet) |
| Rotating 3D models | Mediana builds with different depth, normal and ambient occlusion implementations | [Per-frame timings and quality](../mesh-performance.md#repeated-rendering-during-model-rotation) |
| PNG, TIFF, PDF Flate and runtime migration | Mediana compression paths and .NET 10/11 builds | [Compression](../compression-performance.md#before-and-after) · [.NET 11](../dotnet11.md#before-and-after-measurements) |

## HEIC direction and chroma reconstruction

A HEIC workload identifies the operation direction and the chroma reconstruction
method separately. The decoder exposes [four reconstruction kernels](../chroma-reconstruction.md).
Bilinear is the current default. The original paired measurements explicitly use
nearest neighbor; their timings do not establish the cost of another kernel.

| Direction / stage | Method | Reconstruction / trade-off | Mediana status | Reference / measurements |
| --- | --- | --- | --- | --- |
| Decode: chroma expansion | Nearest neighbor | One sample; least filtering work, possible stepped color edges | Implemented | libheif/libde265; [paired 12 MP](#heic-photo-12mp) and [200 MP](#heic-photo-200mp); [current four-mode runs](../chroma-reconstruction.md#whole-file-measurements) |
| Decode: chroma expansion | Bilinear | Two taps per subsampled axis; smooth edges, possible color-detail blur | Implemented; default | [Complete 12 MP and 200 MP runs](../chroma-reconstruction.md#whole-file-measurements); native sample-location/edge behavior differs |
| Decode: chroma expansion | Bicubic (Catmull-Rom) | Four taps per subsampled axis; broader reconstruction, possible overshoot | Implemented | [Complete 12 MP and 200 MP runs](../chroma-reconstruction.md#whole-file-measurements); independent component-plane checks |
| Decode: chroma expansion | Lanczos3 | Six taps per subsampled axis; windowed sinc, possible ringing | Implemented | [Complete 12 MP and 200 MP runs](../chroma-reconstruction.md#whole-file-measurements); radius-three window and independent component-plane checks |
| Encode: HEVC image and HEIF writing | Separate encoder operation | Subsampling, compression and output quality need separate checks | Not implemented | Decoder results do not establish encoding support |

Nearest neighbor repeats a color sample; bilinear mixes neighboring samples;
bicubic uses a wider cubic neighborhood; Lanczos uses a windowed sinc filter.
Compare speed, memory and color-edge quality with the same chroma siting, range,
precision and color transform. The method name alone does not establish identical
filter coefficients or boundary handling. Encoding needs separate chroma
subsampling, compression quality, file-size and timing checks.

## Measurement contract

- Compare the same input, selected streams/pages, dimensions, precision, color
  interpretation and output operation. A raw decoder result and a PNG preview
  are separate workloads. For documents fix fonts, resolution and page selection.
- Report CPU time, elapsed time and peak resident memory. Elapsed time includes
  processing and waiting. Managed allocations and peak resident memory are
  different quantities.
- Record source revision, build/runtime, reference versions, input hash, options,
  CPU topology/affinity, thread settings, output storage, repetitions and cache
  conditions. Match CPU access explicitly. The same CPU allowance does not imply
  the implementations use identical internal parallelism.
- Use at least three alternating fresh-process pairs for an initial comparison.
  Preserve individual values and report medians plus ranges. Run without other
  heavy jobs for acceptance of small performance changes. Shared-host snapshots
  describe that run, not a universal speed ratio.
- Process the whole file, every frame/sample and finalization where the case
  requires it. Short previews do not represent sustained video transcoding.
  Decode, encode, rendering, remuxing and indexing have separate operations.
- Validate all output samples outside timing. Compare lossless samples exactly;
  disclose lossy rounding and rendering differences. For encoding, record output
  size/bitrate and decoded quality alongside time. A faster low-quality encoder
  does not establish a matched-quality advantage.
- Measure CPU software paths first. Default-thread runs, fixed CPU budgets,
  hardware acceleration, startup latency and reused decoder instances are
  separate comparison series.

HEIF is the image container family; HEIC normally carries HEVC-coded images.
The first HEIC reference here is **libheif + libde265**. AVIF uses HEIF structure
with AV1 and needs its own decoder/measurement. None of these alternatives imply
a runtime dependency for Mediana.

The register is [cases.csv](cases.csv); measured medians are
[results.csv](results.csv). Update their evidence, then run
`python3 tools/format-catalog.py`; `--check` verifies both generated tables.
The [comparison runner](../../benchmarks/Mediana.MediaComparison/README.md)
preserves individual process and sample-validation records. A row enters the
summary only after its input, full operation and output observations are recorded.
