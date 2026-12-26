# VP9 dequantization DC fast path

This comparison decodes all 1,440 frames of the 1280x720 VP9 Profile 0 WebM
input. The dequantizer now handles the DC coefficient once before the AC loop.
The AC loop no longer tests whether every scan position is zero.

Five fresh Release JIT Mediana processes were used for each build on logical
CPU 0. The FFmpeg reference is the exact-input reference from the current VP9
corpus comparison.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 15.182 s | 15.386 s | 71.4 MiB |
| Mediana optimized | 14.991 s | 15.040 s | 71.4 MiB |
| FFmpeg 6.1.1 / libvpx | 9.126 s | 5.680 s | 70.0 MiB |

The specialized DC path reduced median Mediana CPU time by 1.25% and elapsed
time by 2.25%. Peak RSS changed by less than 0.01%. All 1,440 output frame
hashes match the baseline output. The remaining VP9 gap is still visible in
the reference comparison and requires separate work.

Raw counters are in [measurements.jsonl](measurements.jsonl), validation is in
[validation.jsonl](validation.jsonl), and the input identity is in
[metadata.json](metadata.json).

## Reproduction

~~~sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj -c Release --no-restore -p:UseSharedCompilation=false
taskset -c 0 dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll video-corpus vp9-720p-60s.webm output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 2 -copyts -noautorotate -i vp9-720p-60s.webm -map 0:0 -an -sn -dn -c:v rawvideo -pix_fmt yuv420p -fps_mode passthrough -threads 1 -f framehash -hash sha256 reference.framehash
~~~
