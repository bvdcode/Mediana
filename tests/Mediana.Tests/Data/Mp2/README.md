# MPEG Layer II inputs

TwoLAME generated the CRC-protected MPEG-1 joint stereo and MPEG-2 dual-channel
fixtures. FFmpeg 6.1.1 decoded them to interleaved binary32 PCM. The MPEG-PS and
MPEG-TS tests use the MP2 track of the [MPEG-1 video fixture](../Mpeg1Video/README.md).

```sh
ffmpeg -f lavfi -i 'anoisesrc=seed=39:c=white:r=48000' -f lavfi -i 'anoisesrc=seed=87:c=pink:r=48000' \
  -filter_complex amerge -t 0.144 -c:a libtwolame -mode joint_stereo -error_protection 1 -b:a 112k joint.mp2
ffmpeg -f lavfi -i 'aevalsrc=0.3*sin(2*PI*852*t)|0.2*sin(2*PI*1080*t):s=22050' \
  -t 0.3134 -c:a libtwolame -mode dual_channel -error_protection 1 -b:a 80k mpeg2.mp2
for name in joint mpeg2; do
  ffmpeg -c:a mp2float -err_detect crccheck+explode -i "$name.mp2" -c:a pcm_f32le -f f32le "$name.f32le"
done
ffmpeg -c:a mp2float -i ../Mpeg1Video/ipb.mpg -map 0:a:0 -c:a pcm_f32le -f f32le ipb-audio.f32le
gzip -n *.f32le
```
