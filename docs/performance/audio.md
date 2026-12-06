# Audio codec and processing performance

[Performance index](README.md) · [Measurement contract](README.md#measurement-contract)

<!-- comparisons:start -->

| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="flac-track"></a>`flac-track` | decode: Complete 596-second stereo film soundtrack to PCM16 WAVE | Partial | ordinary | FFmpeg | Intel Core i5-12450H | 823 ms / 846 ms / 56 MB | 3,011 ms / 3,056 ms / 29 MB | +261.1% | +266.1% | [Measurements](results/2026-12-01-refresh/README.md) · All 57,262,080 PCM16 samples match |
| <a id="flac-sustained"></a>`flac-sustained` | decode: Complete 10-minute stereo stress stream to PCM16 WAVE | Partial | heavy | FFmpeg | Intel Core i5-12450H | 775 ms / 889 ms / 56 MB | 1,959 ms / 2,110 ms / 29 MB | +137.2% | +152.7% | [Measurements](results/2026-12-01-refresh/README.md) · All 57,600,000 PCM16 samples match |
| <a id="mp3-long"></a>`mp3-long` | decode: Complete 2460.096-second 48 kHz stereo MP3 CBR film soundtrack to PCM16 WAVE | Partial | heavy | FFmpeg | Intel Core i5-12450H | 8,274 ms / 8,345 ms / 57 MB | 17,908 ms / 16,466 ms / 30 MB | +97.3% | +116.4% | [Measurements](results/2026-12-01-refresh/README.md) · All 236,169,216 PCM16 samples compared. RMSE 0.017, max error 1 |
| <a id="aac-multichannel"></a>`aac-multichannel` | decode: Complete 596-second AAC-LC 5.1 soundtrack in M4A to PCM16 WAVE | Partial | heavy | FFmpeg | Intel Core i5-12450H | 1,439 ms / 1,709 ms / 59 MB | 4,103 ms / 4,081 ms / 31 MB | +138.8% | +185.1% | [Measurements](results/2026-12-01-refresh/README.md) · PCM16 RMSE 24.194, max error 11,291. Equal sample counts |
| <a id="audio-resample"></a>`audio-resample` | process: Complete 2460.096-second stereo CBR MP3; mono downmix and 48-to-16 kHz resampling | — | heavy | FFmpeg / libswresample | Intel Core i5-12450H | 7,254 ms / 6,959 ms / 57 MB | 52,878 ms / 51,103 ms / 30 MB | +634.3% | +628.9% | [Measurements](results/2026-12-01-refresh/README.md) · All 39,361,536 PCM16 samples compared. RMSE 5.465, max error 609 |

<!-- comparisons:end -->
