# VP9, Theora, FFV1, DV25 and Motion JPEG decoding

Mediana `af0ddd05` uses .NET 11 Linux x64 Native AOT. FFmpeg 6.1.1 uses
two decoder threads and one raw output thread. Five alternating fresh
process pairs share logical CPUs 2 and 4 of an Intel Core i5-12450H.
Both tools decode to EOF and write a SHA-256 record for every output frame.
Input and output are RAM-backed. Times and decimal peak RSS are medians.

The VP9 and Theora inputs are unmodified [FATE Akiyo WebM](https://fate-suite.ffmpeg.org/vp9-test-vectors/vp90-2-2pass-akiyo.webm)
and [FATE Theora Ogg](https://fate-suite.ffmpeg.org/vp3/offset_test.ogv).
The three AVI files share the first six seconds of Xiph Chimera Aerial.

| Input | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS | Frames | Output check |
| --- | ---: | ---: | ---: | --- |
| FATE Theora offset test | 53.4 ms / 53.6 ms / 69.1 MB | 37.6 ms / 36.7 ms / 26.0 MB | 10 | All 10 frame hashes and timings match |
| Xiph Aerial FFV1 v3 720p30 | 9,649.2 ms / 9,362.2 ms / 68.7 MB | 13,674.9 ms / 13,667.7 ms / 28.4 MB | 180 | All 180 frame hashes and timings match |
| Xiph Aerial DV25 PAL | 508.9 ms / 290.8 ms / 61.5 MB | 734.0 ms / 732.9 ms / 20.6 MB | 150 | 150 frames with matching clocks. Native YUV PSNR 63.00 dB, max error 1 |
| Xiph Aerial Motion JPEG 720p30 | 2,730.3 ms / 1,894.9 ms / 99.0 MB | 8,981.4 ms / 8,969.0 ms / 36.7 MB | 180 | 180 frames with matching clocks. RGBA PSNR 47.87 dB, max error 41 |
| FATE Akiyo VP9 Profile 0 | 66.0 ms / 58.8 ms / 58.0 MB | 88.0 ms / 85.9 ms / 20.2 MB | 50 | All 50 frame hashes and PTS match. 17 durations differ and the final duration is unknown in Mediana |

[Process measurements](measurements.jsonl) · [Ranges](ranges.csv) · [Frame verification](validation.jsonl) ·
[Raw sample errors and digests](sample-quality.jsonl) · [Input hashes and commands](metadata.json)

## Output details and open inputs

- **VP9.** Every visible picture and PTS matches. Mediana derives 33 or
  34 ms display intervals from adjacent timestamps. FFmpeg reports 33 ms
  for every duration on this input. Mediana leaves the last duration unknown.
- **Theora.** On FATE `empty_theora_packets.ogv`, Mediana returns all 157
  displayed pictures. FFmpeg returns nine coded pictures. Holding each of
  those nine pictures until the next coded timestamp, and using the Ogg
  end granule for the final interval, agrees with each of the 157 Mediana
  frame hashes. Zero-length packets represent duplicate frames.
  [Theora specification, section 3.2](https://www.theora.org/doc/Theora.pdf#page=33)
- **Ogg/Vorbis.** FATE `bear.ogv` still fails to open because of its audio
  granules. The first two non-final audio pages have granule zero.
  Independent libvorbis block durations give 128 samples by the end of the
  second page. Later page granules also diverge from the accumulated
  overlap-add durations. [Vorbis I encapsulation](https://xiph.org/vorbis/doc/Vorbis_I_spec.html)
- **DVCPRO HD.** The FATE 720p MOV is separate from PAL DV25. Its `dvhq`
  sample entry is currently unsupported.
- **Motion JPEG.** The reference converts full-range YUV to RGBA with
  nearest-neighbor chroma. The [inverse transform comparison](../2026-12-06-mjpeg-idct/README.md)
  uses centered bilinear chroma and measures the optimized decoder.
  [FATE `mjpeg_field_order.avi`](https://fate-suite.ffmpeg.org/mjpeg/mjpeg_field_order.avi)
  is an open decode case. Each of its three nonempty packets has two 468 × 156
  JPEG fields with AVI1 markers and no Huffman table segments. Mediana rejects
  the first scan. FFmpeg outputs three 468 × 312 pictures at packet PTS 0, 6
  and 8. [OpenDML Motion JPEG DIB](https://www.jmcgowan.com/odmlff2.pdf#page=37)

## Xiph Aerial input preparation

The [Xiph Aerial source](https://media.xiph.org/video/derf/Chimera/Netflix_Aerial_4096x2160_60fps_10bit_420.y4m)
has SHA-256 `d7434df5a5c877d152bac7fddefc30b0088ddcce9f193ccb5a2727177f498aa0`.
Prepare the 180-frame Y4M shared with the ProRes benchmark, and the
three complete AVI streams, using FFmpeg 6.1.1.

```sh
ffmpeg -nostdin -v error -xerror -threads 1 -filter_threads 2 \
  -i Netflix_Aerial_4096x2160_60fps_10bit_420.y4m -map 0:v:0 -t 6 \
  -vf 'crop=3840:2160,scale=1280:720:flags=area,fps=30,format=yuv422p10le' \
  -strict -1 -f yuv4mpegpipe aerial-720p30-422p10.y4m
ffmpeg -nostdin -v error -xerror -i aerial-720p30-422p10.y4m -map 0:v:0 -an \
  -filter_threads 2 -vf 'format=yuv420p' \
  -c:v ffv1 -level 3 -coder 1 -context 1 -slices 4 -slicecrc 1 -g 25 -threads 2 \
  aerial-720p30-ffv1.avi
ffmpeg -nostdin -v error -xerror -i aerial-720p30-422p10.y4m -map 0:v:0 -an \
  -filter_threads 2 -vf 'scale=720:576:flags=area,fps=25,format=yuv420p,setsar=64/45' \
  -c:v dvvideo -pix_fmt yuv420p -threads 2 aerial-576p25-dv.avi
ffmpeg -nostdin -v error -xerror -i aerial-720p30-422p10.y4m -map 0:v:0 -an \
  -filter_threads 2 -vf 'format=yuvj420p' -c:v mjpeg -q:v 5 -threads 2 \
  aerial-720p30-mjpeg.avi
```
