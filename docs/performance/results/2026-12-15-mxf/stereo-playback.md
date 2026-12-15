# Playing two mono tracks as stereo in MXF

[Playback API](../../../playback.md) · [MXF reader](README.md)

The test opens an OP1a file in memory, selects two mono audio tracks, decodes
them through the playback API, consumes interleaved float32 stereo through
end of stream and disposes the player. Video remains in the container and
is disabled for playback. The two builds of Mediana and ManagedCodecs produced the same
sample counts and SHA-256 digests as FFmpeg 6.1.1. The comparisons include
opening, audio decoding, buffering, channel alignment and delivery. They
exclude disk reads, device output, fixture generation and hashing.

## Linux x64 Native AOT

.NET SDK 11.0.100, Release with the default instruction set, Core i5-12450H,
logical CPUs 2 and 6 on separate physical cores. The scalar baseline pairs
one sample at a time. Mediana `8dd76458` converts and interleaves eight
samples per channel at a time, including on targets with 128-bit SIMD.
A final partial block uses the scalar path.

| Audio and edit rate | Implementation | Wall ms | CPU ms | Allocated MiB | Peak RSS MiB |
|---|---|---:|---:|---:|---:|
| PCM16, 25 fps, 60 s | Mediana scalar | 68.15 | 68.04 | 1.59 | 37.15 |
| | Mediana SIMD | 10.84 | 10.83 | 1.59 | 37.23 |
| | ManagedCodecs 0.19.0 | 19.51 | 30.91 | 57.18 | 50.29 |
| PCM24, 30000/1001 fps, 60.06 s | Mediana scalar | 69.02 | 69.37 | 2.26 | 43.57 |
| | Mediana SIMD | 13.86 | 14.11 | 2.26 | 43.50 |
| | ManagedCodecs 0.19.0 | 22.95 | 41.67 | 62.91 | 60.50 |
| PCM24, 50 fps, 30 s | Mediana scalar | 36.13 | 36.89 | 1.89 | 34.64 |
| | Mediana SIMD | 8.16 | 8.62 | 1.89 | 34.71 |
| | ManagedCodecs 0.19.0 | 12.61 | 20.72 | 33.22 | 49.06 |

Each row is the median of three process runs in rotated order. Each process
first checked the output, warmed up three times, then ran 21 iterations.
Wall time is the median of individual iterations. CPU and allocated bytes
are process totals over the batch divided by 21, including all threads.
Peak RSS is the process high-water mark, including input and retained pools.

Mediana uses `MxfReaderFactory`, `PcmDecoderFactory`, a fresh
`RandomAccessStreamByteSource` over the input bytes, and `OpenPlaybackAsync`
with video disabled and stream indices 1 and 2. One `AdvanceAsync` beyond
the file duration delivers all samples through a synchronous callback.
ManagedCodecs.Playback uses `AudioPlayer(Stream, PlaybackOptions)` with
`PairMonoTracks = true`. After `Start()`, the consumer calls `TakeAudio()`
until `IsFinished` and checks `Error`. The player uses a worker thread.
The table uses `Thread.Yield()` on an empty queue, which incurs polling CPU
time. With a 1 ms sleep instead, CPU fell to 24.06, 27.53 and 17.38 ms.
Wall time rose to 51.83, 61.97 and 51.58 ms respectively. These are playback
API measurements. They do not isolate PCM decoder speed.

## Inputs and validation

The first two files use the [mono pair generation command](../../../../tests/Mediana.Tests/Data/Mxf/README.md)
with all three durations changed to 60 and 60.06 seconds respectively.
For the second file also change the video rate to 30000/1001 and the audio
codec to pcm_s24le. The fractional rate exercises variable sample counts.
The third file uses a tone and a sweep with MPEG-2 B pictures.

```sh
ffmpeg -f lavfi -i "testsrc2=size=128x96:rate=50:duration=30" -f lavfi -i "aevalsrc=0.75*sin(2*PI*997*t):s=48000:d=30" -f lavfi -i "aevalsrc=sin(2*PI*(220+33*t)*t):s=48000:d=30" -map 0:v -map 1:a -map 2:a -c:v mpeg2video -bf 2 -g 25 -threads 1 -pix_fmt yuv420p -c:a pcm_s24le -ar 48000 -fflags +bitexact -flags:v +bitexact -flags:a +bitexact -f mxf sweep.mxf
ffmpeg -v error -i input.mxf -filter_complex '[0:a:0][0:a:1]join=inputs=2:channel_layout=stereo:map=0.0-FL|1.0-FR[out]' -map '[out]' -c:a pcm_f32le -f hash -hash sha256 -
```

| Audio | Blocks | Samples per channel | SHA-256 of the interleaved float32 LE output |
|---|---:|---:|---|
| 25 fps | 1500 | 2880000 | `274b54c2f4d1a6f22ffbe7c5a6358bdfc67f6bd22e99df434ac5497bdbd71a3d` |
| 30000/1001 fps | 1800 | 2882880 | `e1672fea5ee5dc0c0e3c793f3ee3b0eb68bffdf972730adb848f946c2a8c8743` |
| 50 fps | 1500 | 1440000 | `9f4acc98c6edddf7360b7bab703e053a828beee0d69046b9cb05d9571f2058de` |
