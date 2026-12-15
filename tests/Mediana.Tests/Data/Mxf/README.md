# MXF regression inputs

FFmpeg 6.1.1 created these files from generated images and audio. Except for the 30000/1001 drop-frame timecode test, video
timestamps below use 25 edit units per second. The H.264 material has B
pictures with zero index temporal offsets. The MPEG-2 track has B pictures
with signed offsets and multiple GOPs. The sound-only clip contains three
complete groups of 1920 samples after the muxer's final padding.

```sh
ffmpeg -f lavfi -i testsrc2=size=96x64:rate=25:duration=1 -f lavfi -i sine=frequency=997:sample_rate=48000:duration=1 -map 0:v -map 1:a -c:v libx264 -threads 1 -pix_fmt yuv420p -g 10 -bf 2 -sc_threshold 0 -c:a pcm_s16le -fflags +bitexact -f mxf av.mxf
ffmpeg -f lavfi -i testsrc2=size=96x64:rate=25:duration=1 -map 0:v -threads 1 -g 10 -bf 2 -sc_threshold 0 -pix_fmt yuv420p -fflags +bitexact -flags:v +bitexact -c:v mpeg2video -q:v 4 -f mxf_opatom mpeg.mxf
ffmpeg -f lavfi -i sine=frequency=718:sample_rate=48000:duration=0.11 -c:a pcm_s24le -fflags +bitexact -f mxf_opatom pcm.mxf
ffmpeg -f lavfi -i color=black:size=720x576:rate=25:duration=0.24 -f lavfi -i sine=frequency=777:sample_rate=48000:duration=0.24 -c:v mpeg2video -g 1 -pix_fmt yuv422p -b:v 30000k -minrate 30000k -maxrate 30000k -bufsize 1200000 -rc_init_occupancy 1200000 -threads 2 -flags +ildct+low_delay -intra_vlc 1 -non_linear_quant 1 -qmax 28 -c:a pcm_s16le -ar 48000 -ac 2 -f mxf_d10 -fflags +bitexact d10.mxf
ffmpeg -f lavfi -i testsrc2=size=96x64:rate=30000/1001:duration=0.1 -f lavfi -i sine=frequency=2300:sample_rate=48000:duration=0.1 -c:v mpeg2video -g 1 -threads 1 -c:a pcm_s24le -timecode '01:01:00;02' -fflags +bitexact -f mxf tc.mxf
gzip -n d10.mxf
ffmpeg -v error -threads 1 -i mpeg.mxf -map 0:v -fps_mode passthrough -f rawvideo - | gzip -n >mpeg.yuv.gz
ffmpeg -v error -threads 1 -i av.mxf -map 0:v -vf setpts=N -fps_mode passthrough -f rawvideo - | sha256sum
```

For each uncompressed MXF file, compute the concatenated payload hashes with
`ffmpeg -v error -i input.mxf -map 0 -c copy -f streamhash -hash sha256 -`.
The MPEG-2 image test allows the same three-level inverse transform
tolerance as the existing 4:2:2 tests. H.264 and audio comparisons are exact.

The audio decoder test also checks 24-bit PCM expanded to signed 32-bit
samples with `ffmpeg -v error -i input.mxf -map 0:a -c:a pcm_s32le -f s32le - | sha256sum`.

The interleaved AVC fixture contains 575 pictures in three body partitions.
Each index segment begins in the partition after the pictures it describes.
Random access points at edit units 275 and 550 exercise both boundaries.

```sh
ffmpeg -f lavfi -i testsrc=size=64x48:rate=25:duration=23 -map 0:v -threads 1 -g 25 -bf 2 -sc_threshold 0 -pix_fmt yuv420p -fflags +bitexact -flags:v +bitexact -c:v libx264 -f mxf parts.mxf
ffmpeg -v error -i parts.mxf -map 0 -c copy -f streamhash -hash sha256 -
gzip -n parts.mxf
```

The clip-wrapped AVC fixture contains three GOPs and 75 pictures. Its edit
unit offsets and sequence header flags exercise sparse and grouped reads.

```sh
ffmpeg -f lavfi -i testsrc=size=64x48:rate=25:duration=3 -map 0:v -threads 1 -g 25 -bf 2 -sc_threshold 0 -pix_fmt yuv420p -fflags +bitexact -flags:v +bitexact -c:v libx264 -f mxf_opatom avc-atom.mxf
ffmpeg -v error -i avc-atom.mxf -map 0 -c copy -f streamhash -hash sha256 -
gzip -n avc-atom.mxf
```

The stereo playback fixture has two independent 48 kHz mono tracks. Each
channel has a distinct ramp that can be checked at every sample after a seek.

```sh
ffmpeg -f lavfi -i "color=size=64x48:rate=25:duration=0.16" -f lavfi -i "aevalsrc='(mod(n,257)-128)/256':s=48000:d=0.16" -f lavfi -i "aevalsrc='(126-mod(n,251))/256':s=48000:d=0.16" -map 0:v -map 1:a -map 2:a -c:v mpeg2video -bf 0 -g 1 -threads 1 -pix_fmt yuv420p -c:a pcm_s16le -ar 48000 -fflags +bitexact -flags:v +bitexact -flags:a +bitexact -f mxf pair.mxf
gzip -n pair.mxf
```
