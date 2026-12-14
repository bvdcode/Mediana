# Indexed audio blocks

The `block-*` files contain two synthetic sine waves. FFmpeg 6.1.1 generated the
files with the following command for each codec and extension.

```sh
ffmpeg -f lavfi -i "aevalsrc=0.25*sin(1580*t)|0.7*sin(2210*t):sample_rate=$rate:duration=$seconds" \
    -fflags +bitexact -flags:a +bitexact -c:a "$codec" "block-$codec.$extension"
```

| Codec | Container | Hz | Seconds | Reference PCM |
| --- | --- | ---: | ---: | --- |
| adpcm_ms, adpcm_ima_wav, pcm_mulaw | avi | 8000 | 0.15 | s16le |
| pcm_alaw | mov | 8000 | 0.15 | s16le |
| pcm_s24be | mov | 8000 | 0.01 | s32le |
| pcm_s24le | mp4 | 8000 | 0.01 | s32le |
| pcm_f32be | mp4 | 8000 | 0.01 | f32le |
| pcm_f64le | mov | 96000 | 0.001 | f64le |

[PcmContainerBlockTests](../../PcmContainerBlockTests.cs) checks the sample clock,
the SHA-256 of the complete interleaved output and seeking back from EOF.
Reference hashes use `ffmpeg -v error -i "$file" -f "$format" - | sha256sum`.
AVI ADPCM includes the final complete block.

The packed 24-bit MP4 has an inconsistent 32-bit `pcmC` declaration. Its
reference comes from the same signal in the big-endian 24-bit MOV and from
decoding the original sample bytes at the width recorded in the MP4 index.

```sh
ffmpeg -v error -i block-pcm_s24le.mp4 -map 0:a -c:a copy -f data - | \
    ffmpeg -v error -f s24le -ar 8000 -ac 2 -i - -f s32le - | sha256sum
```
