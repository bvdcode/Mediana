# AVI filler chunks and selected video tracks

AVI reads the declared extent of file-level `JUNK` chunks without reading
their contents. A request for one stream builds its packet index and
preserves the original indices and declarations of the other streams.
[AVI RIFF other data chunks](https://learn.microsoft.com/en-us/windows/win32/directshow/avi-riff-file-reference#other-data-chunks)

## MPEG-4 Visual video beside Ogg audio

[FFmpeg Samples mode3_ogg.avi](https://samples.ffmpeg.org/avi/ogg/mode3_ogg.avi)
contains 201 progressive 352 × 288 MPEG-4 Visual pictures. A 1,944-byte
`JUNK` chunk follows the declared RIFF extent. The unselected audio stream
stores variable-length Ogg pages even though its AVI header declares a
four-byte sample size.

Five alternating fresh-process pairs compare complete video decode with
native YUV frame hashes. Mediana `ae072c58` uses .NET 11 Linux x64 Native AOT.
FFmpeg 6.1.1 uses two decoder threads and one output thread. Both commands
run on logical CPUs 2 and 4 of an Intel Core i5-12450H with RAM-backed inputs
and outputs.

| Decoder | CPU median | Elapsed median | Peak RSS median |
| --- | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 147.5 ms | 138.7 ms | 57.9 MB |
| Mediana | 131.6 ms | 118.4 ms | 20.3 MB |

All 30,564,864 YUV samples were compared in presentation order. Aggregate
PSNR is 60.54 dB and maximum luma/Cb/Cr errors are 3/2/2. Mediana places the
coded VOP clock on the AVI track's declared origin. FFmpeg starts one AVI frame
period later and reports constant
AVI frame durations. After subtracting each start PTS, the largest
timestamp difference is 60 microseconds.

[Process measurements](measurements.jsonl) · [Frame comparison](validation.jsonl) ·
[Input and command metadata](metadata.json) · [Sample and timing errors](sample-quality.json)

## Existing AVI videos before and after stream selection

Five alternating pairs compare `73d8ea13` and `ae072c58` under the same
conditions. All 856 YUV frame hashes, presentation timestamps and durations
match between the two builds.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| Xvid with MP3, 591 frames | 390.7 ms / 377.9 ms / 23.9 MB | 393.6 ms / 363.7 ms / 22.7 MB |
| Video-only packed Xvid, 265 frames | 215.8 ms / 205.5 ms / 21.5 MB | 218.3 ms / 200.6 ms / 21.6 MB |

[Regression measurements](regression-measurements.jsonl) · [Exact frame validation](regression-validation.jsonl) ·
[Regression inputs and commands](regression-metadata.json)

## Open MPEG-4 Visual cases

| Original input | Remaining constraint |
| --- | --- |
| [Numbers Xvid](https://samples.ffmpeg.org/ffmpeg-bugs/numbers-bug/numbers.avi) and [Color16 Xvid](https://samples.ffmpeg.org/V-codecs/MPEG4/color16.avi) | The reader reaches the in-band object layer after the zero-filled format extension. The files carry 10 and 117 in-order I/P VOPs with a constant coded timestamp. AVI supplies distinct timestamps, but the current MPEG-4 Visual index requires increasing VOP clocks. |
| [DivX5 01.avi](https://samples.ffmpeg.org/V-codecs/DX50-DivX5/01.avi) | The bounded filler chunk is accepted. The stream requires MPEG-4 Visual S-VOP sprite reconstruction. |
| [Packed DivX m.avi](https://samples.ffmpeg.org/ffmpeg-bugs/m.avi) | Video selection reaches MPEG-4 Visual S-VOPs without normalizing the unrelated MP3. The audio contains 229 complete frames and a final frame with 64 of its declared 384 bytes. |
