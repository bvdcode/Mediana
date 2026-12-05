# Matroska to faststart MP4 with adaptive H.264 and AAC

Release 0.1.75, revision `a7b11bd4`, and FFmpeg 6.1.1 with libx264 encode complete files on an Intel Core i5-12450H. Both tools run on the same two physical cores, Linux x64. Mediana uses .NET 11 Native AOT. Each timed row is the median of five full processes after one warm-up. The order rotates between arms. CPU includes user and system time, and RSS covers the entire process. The conversions include audio, muxing, and moving the index ahead of the media payload.

| Input | Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MP4 bytes | PSNR (dB) | SSIM |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Film 720p30 | Mediana 0.1.75 | 2.00 | 3.11 | 61.0 | 1,370,226 | 52.107 | 0.994843 |
| Film 720p30 | Mediana develop | 2.18 | 3.09 | 59.8 | 1,370,276 | 52.107 | 0.994843 |
| Film 720p30 | x264 veryfast | 2.28 | 3.54 | 186.1 | 1,698,809 | 52.081 | 0.995034 |
| Synthetic 1080p24 | Mediana 0.1.75 | 7.59 | 10.08 | 109.8 | 31,157,484 | 54.642 | 0.999205 |
| Synthetic 1080p24 | Mediana develop | 6.48 | 9.51 | 108.5 | 31,157,534 | 54.642 | 0.999205 |
| Synthetic 1080p24 | x264 veryfast | 5.04 | 9.49 | 318.3 | 25,994,176 | 54.653 | 0.999423 |

A separate follow-up on the film alternates twelve pairs in a seeded, balanced order. Release and candidate medians are 1.96 and 1.92 s elapsed, 3.07 and 3.06 s CPU, and 61.6 and 59.7 MiB peak RSS.

On the 1080p input the candidate emits 9 I and 423 P pictures. The veryfast reference emits 2 I, 275 P and 155 B pictures. The encoded video payload accounts for 5,164,211 bytes of the size difference.

The comparison uses Mediana quality 20. The measured x264 veryfast points use CRF 18.2 on film and 10.85 on the synthetic clip. The literal FFmpeg command, using its default medium preset and CRF 20, produces the following distinct operating points.

| Input | Elapsed (s) | CPU (s) | Peak RSS (MiB) | FFmpeg MP4 bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Synthetic 1080p24 | 10.33 | 17.21 | 517.2 | 14,825,347 | 48.697 | 0.997861 |
| Film 720p30 | 3.47 | 5.93 | 279.4 | 870,591 | 51.620 | 0.994512 |

Adaptive quantization now checks stationary regions against the reconstructed reference. It removes a separate history buffer of 385 bytes per coded macroblock (1,386,000 bytes at 720p and 3,141,600 bytes at 1080p). Per-QP skip bounds are computed once.

## Quality checks

FFmpeg independently decodes every output audio and video track. The checks require H.264 YUV420P8, AAC-LC, the source geometry and frame count, relative presentation timestamps within one Matroska tick, and the MP4 movie header before the media payload. PSNR and SSIM compare displayed frames against the decoded input by ordinal after checking timing. The file-size column includes audio and container overhead. The synthetic MKV starts video at 21 ms. Mediana preserves that origin and FFmpeg rebases it to zero.

| Input | Frames | Release → candidate bytes | Release → candidate PSNR | Release → candidate SSIM |
| --- | ---: | ---: | ---: | ---: |
| Synthetic 1080p24 | 432 | 31,157,484 → 31,157,534 | 54.642 → 54.642 | 0.999205 → 0.999205 |
| Film 720p30 | 150 | 1,370,226 → 1,370,276 | 52.107 → 52.107 | 0.994843 → 0.994843 |
| Grain 540p30 | 120 | 18,945,747 → 18,945,747 | 41.921 → 41.921 | 0.958090 → 0.958090 |
| Moving grid 480p24 | 96 | 1,399,736 → 1,399,737 | 53.889 → 53.889 | 0.999096 → 0.999096 |

Enabling in-loop deblocking throughout the movie improved film PSNR by 0.21 dB and reduced file size by 3.4%. On the moving grid it cost 6.05 dB and increased size by 5.4%. The default adaptive encoding policy retains the existing filter setting.

## Reproduction

The film input contains 150 frames at 1280×720. The synthetic clip contains 432 frames at 1920×1080. Source hashes, the two generated graphics and grain filter graphs, each timing sample, video payload bytes and quality metrics are in [measurements.json](measurements.json). Generate the Matroska inputs with FFmpeg.

```sh
ffmpeg -i film.y4m -f lavfi -i sine=frequency=440:sample_rate=48000:duration=5 \
  -map 0:v:0 -map 1:a:0 -c:v libx264 -preset veryfast -crf 12 -threads:v 2 \
  -vf setsar=1 -pix_fmt yuv420p -c:a pcm_s16le film.mkv
ffmpeg -i synthetic.mp4 -map 0 -c copy synthetic.mkv
```

Run the following Bash commands for each input on the same CPU set. Set `REFERENCE_CRF` to the measured x264 point for that clip. To repeat the literal FFmpeg comparison, omit the preset and use CRF 20.

```bash
input=film.mkv
REFERENCE_CRF=18.2
measure=(/usr/bin/time -f 'wall=%e user=%U sys=%S RSS_KiB=%M' taskset -c 2,4)
mapping=(-map 0:V:0 -map '0:a?' -c:v libx264 -pix_fmt yuv420p)
audio=(-c:a aac -profile:a aac_low -b:a 128k -movflags +faststart)
"${measure[@]}" mediana -y -i "$input" "${mapping[@]}" -crf 20 "${audio[@]}" mediana.mp4
"${measure[@]}" ffmpeg -y -i "$input" "${mapping[@]}" -preset veryfast -crf "$REFERENCE_CRF" "${audio[@]}" x264.mp4
```

Use the input's frame rate for alignment after checking the frame counts and PTS. This example measures both metrics on the 30 fps film.

```bash
clock="settb=1/30,setpts=N"
ffmpeg -nostats -i mediana.mp4 -i film.mkv -filter_complex \
  "[0:v]$clock,split[a][b];[1:v]$clock,split[c][d];[a][c]psnr=shortest=1[p];[b][d]ssim=shortest=1[s]" \
  -map "[p]" -map "[s]" -f null -
```
