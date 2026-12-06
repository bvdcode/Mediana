# H.264 B-picture encoding

[Sustained H.264 transcoding report](README.md#b-picture-experiments)

## Single B-picture experiment

One complete three-arm comparison on P cores 0 and 6 uses the same
30-minute input and a 40-frame independent group queue. The experimental
encoder uses one non-reference B picture between P anchors and temporal
direct prediction. Its base QP is 25 with temporal quantization on the
anchors and QP28 for B pictures. The P-only control uses temporal QP26.
FFmpeg uses libx264 `veryfast` with CRF18.45.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, P only | 496.654 | 927.280 | 163.91 | 907,384,256 | 45.404394 | 0.987800 |
| Mediana, experimental B pictures | 455.116 | 835.808 | 171.75 | 932,066,964 | 45.486004 | 0.988205 |
| FFmpeg/libx264 veryfast | 349.233 | 577.070 | 171.71 | 674,805,884 | 45.403264 | 0.990958 |

The B-picture experiment uses 8.4% less elapsed time and 9.9% less CPU
time than the P-only control, with 2.7% more MPEG-TS bytes and 0.082 dB
higher PSNR. At a similar PSNR to libx264, it uses 1.30× the elapsed time,
1.45× the CPU time and 1.38× the transport bytes. Independent decode checks
all 43,201 pictures for each arm. Both Mediana streams start at one second,
have strictly increasing DTS and reproduce the source-relative presentation
timeline to within 1/180000 s. [Measurements and validation](single-b-picture.json).

A separate run on the same cores increases the B-picture quantizer to 29.
It uses 430.837 s elapsed, 807.441 CPU s and 166.00 MiB peak RSS.
The 906,216,212-byte transport is within 0.13% of the P-only size.
The decoded PSNR is 45.295282 dB and SSIM is 0.987919. All 43,201
pictures and source-relative clocks pass the same validation.

## B-picture encoding through the library

The Native AOT benchmark uses the library option through
`h264-fast-cabac-transcode {input} {output} 25 groups 40 --b-pictures`.
It uses the same P cores, input, temporal quantization and output storage.
The library's B-picture quantizer offset is 4 and its decode lead is 100 ms.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, B pictures at QP29 | 887.920 | 784.160 | 163.75 | 906,216,212 | 45.295282 | 0.987919 |

The library output reproduces the calibrated experiment's file size,
PSNR, SSIM and source-relative presentation clocks. All 43,201 pictures
decode independently with strictly increasing DTS. Against the previously
measured P-only control above, CPU time is 15.4% lower and transport
size is 0.13% smaller. Background CPU activity was high during this
separate observation. Its elapsed time has no paired control in that
workload period. [Measurement and output checks](bidirectional-product.json).

## Current build on the same cores

One observation per mode on physical P cores 0 and 6 uses the same Native
AOT executable for the P-only mode at base QP26 and the B-picture mode
at base QP25 with an offset of 4 on B pictures. FFmpeg runs between the
two Mediana modes with two decoder and encoder threads and CRF18.45. The
complete input, GOP interval and tmpfs output storage are shared.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, P only | 479.540 | 891.15 | 172.25 | 907,384,256 | 45.404394 | 0.987800 |
| Mediana, B pictures | 411.870 | 770.17 | 170.75 | 906,216,212 | 45.295282 | 0.987919 |
| FFmpeg/libx264 veryfast | 326.330 | 550.20 | 172.03 | 674,805,884 | 45.403264 | 0.990958 |

The B-picture mode reduces elapsed time by 14.1% and CPU time by 13.6%.
Against FFmpeg, it takes 26.2% longer and uses 40.0% more CPU with peak RSS
within 1.3 MiB. Its transport is 34.3% larger, PSNR is 0.108 dB lower and
SSIM is 0.0030 lower. Estimated other work on the pinned cores accounts
for 25.61, 19.28 and 41.91 CPU seconds in table order.

Full independent decoding of the B-picture output verifies all 43,201
frames, strictly increasing DTS and source-relative PTS within
1/180,000 s. The P-only and FFmpeg outputs match their previously
decoded transports byte for byte. [Timings, commands and output checks](bidirectional-current.json).
