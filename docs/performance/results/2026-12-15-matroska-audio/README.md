# Matroska audio startup and packet throughput

[Input API](../../../matroska-ebml.md#sequential-input) · [Measurements](measurements.csv) · [Short audio hashes](short.csv) · [Video and audio hashes](validation.csv) · [MPEG audio decoding](audio-check.csv)

## Packet reads

The comparison covers opening, reading every compressed packet in storage order and disposing the reader. The files were already in memory. The times exclude decoding, hashing and file I/O. The indexed mode also prepares seeking, range reads and presentation order. Only the sequential passes are compared across libraries.

All times are microseconds per file. Arrows show Mediana from `d1fd4cb6` to `ed078507`. The last two columns give the change in sequential elapsed time relative to the earlier Mediana and ManagedCodecs.Containers 0.19.0, respectively. A negative value means less elapsed time.

### Short audio

The open column measures a separate sequential open and disposal without a packet request. The AAC inputs contain a single lace of three frames. Vorbis startup includes validating the setup header and reading mode flags for sample counting.

| Input | Packets | Open | Sequential | ManagedCodecs | vs earlier | vs ManagedCodecs |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| aac-lace-ebml.mka | 3 | 5.4 → 3.0 | 7.1 → 4.4 | 3.7 | -38.0% | +18.9% |
| aac-lace-group-ebml.mka | 3 | 5.4 → 3.2 | 7.7 → 5.0 | 4.0 | -35.1% | +25.0% |
| aac-lace-fixed.mka | 3 | 5.3 → 3.0 | 7.0 → 4.4 | 3.8 | -37.1% | +15.8% |
| aac-lace-xiph.mka | 3 | 5.5 → 3.0 | 7.3 → 4.6 | 3.7 | -37.0% | +24.3% |
| opus-mono.webm | 52 | 7.0 → 4.4 | 19.5 → 16.2 | 15.1 | -16.9% | +7.3% |
| vorbis-mono.webm | 46 | 21.3 → 9.7 | 33.1 → 20.8 | 13.5 | -37.2% | +54.1% |

Sequential reading still took 0.6–1.0 µs longer than ManagedCodecs on the four AAC inputs, 1.1 µs longer on Opus and 7.3 µs longer on Vorbis. The biggest reduction in startup time came from Vorbis. Its setup reader counts occupied leaves while unpacking codeword lengths. Tests cover the last valid leaf at depth 32, an extra leaf, truncated headers and bit windows at every alignment.

### Video with audio

| Input | Packets | Indexed | Sequential | ManagedCodecs | vs earlier | vs ManagedCodecs |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| vp8-opus.webm | 588 | 341.3 → 336.4 | 146.4 → 127.6 | 172.9 | -12.8% | -26.2% |
| vp9-vorbis.webm | 566 | 350.4 → 330.3 | 148.6 → 131.9 | 156.7 | -11.2% | -15.8% |
| av1-opus.webm | 588 | 332.5 → 324.1 | 134.4 → 129.7 | 164.1 | -3.5% | -21.0% |
| long.webm | 9001 | 5023.0 → 4926.9 | 2005.6 → 1835.5 | 3235.5 | -8.5% | -43.3% |
| live.webm | 588 | 338.1 → 323.9 | 139.6 → 127.5 | 174.7 | -8.7% | -27.0% |
| live.mkv | 588 | 345.2 → 343.0 | 147.7 → 130.1 | 174.0 | -11.9% | -25.2% |
| avc-aac.mkv | 2043 | 1344.0 → 1223.0 | 667.3 → 503.7 | 976.1 | -24.5% | -48.4% |

Sequential elapsed time was 15.8–48.4% lower than ManagedCodecs on these seven inputs. The two live containers carry the same media as `vp8-opus.webm`. Small differences in indexed wall time were sensitive to run order. On the two-minute input a separate three-process run measured 4.92 ms before and 4.89 ms after. The larger improvement for AVC with AAC held in both runs.

### CPU and memory

Each pair shows Mediana / ManagedCodecs for sequential reads. The allocation column includes both Mediana versions. RSS is the peak working set of a process including the runtime, input and test buffers. CPU and allocations cover the timed operation only.

| Input | CPU µs | Managed bytes | Peak RSS MiB |
| --- | ---: | ---: | ---: |
| aac-lace-ebml.mka | 4.4 / 3.7 | 6696 → 5552 / 69144 | 54.99 / 53.87 |
| aac-lace-group-ebml.mka | 5.0 / 4.0 | 6696 → 5552 / 69144 | 54.96 / 53.69 |
| aac-lace-fixed.mka | 4.4 / 3.8 | 6696 → 5552 / 69128 | 55.04 / 53.7 |
| aac-lace-xiph.mka | 4.5 / 3.7 | 6696 → 5552 / 69144 | 55.05 / 53.7 |
| opus-mono.webm | 16.2 / 15.1 | 15688 → 14360 / 85104 | 54.99 / 53.96 |
| vorbis-mono.webm | 20.8 / 13.5 | 18304 → 16744 / 89320 | 55.2 / 54.01 |
| vp8-opus.webm | 127.7 / 173.0 | 109267 → 107723 / 649208 | 56.48 / 57.93 |
| vp9-vorbis.webm | 132.0 / 156.4 | 108619 → 106843 / 516824 | 56.31 / 57.96 |
| av1-opus.webm | 129.6 / 164.1 | 109139 → 107483 / 565520 | 56.33 / 57.83 |
| long.webm | 1836.5 / 3145.7 | 1539002 → 1537458 / 7171824 | 59.22 / 90.73 |
| live.webm | 127.7 / 174.8 | 109003 → 107723 / 649192 | 56.51 / 58.2 |
| live.mkv | 130.0 / 174.1 | 109011 → 107731 / 649240 | 56.55 / 57.93 |
| avc-aac.mkv | 504.2 / 964.5 | 367299 → 365411 / 3841768 | 58.36 / 89.45 |

Managed allocations were lower on all thirteen inputs. On short audio, peak RSS was about 1–1.4 MiB higher. Every pass ended with zero live bytes in the media allocator. Sequential readers borrow metadata from the active read window and copy stream configurations before the window expires. Unlaced SimpleBlocks no longer require a separate block parser buffer. Indexed reads reuse an audio timing entry for duration, validation and padding.

## Reproduction and checks

Use the [previous measurement setup and video input commands](../2026-12-15-webm-index/README.md#reproduction) and [checked-in audio inputs](../../../../tests/Mediana.Tests/Data/Matroska/README.md). Release builds used .NET SDK 11.0.100, runtime async, Linux x64 and an Intel Core i5-12450H with logical CPUs 2 and 4. Set `DOTNET_PROCESSOR_COUNT=2` and `DOTNET_TieredCompilation=0`. Use eight warm-up passes, then seven batches per process and three fresh processes per input and operation. Report the median of process medians with the execution order rotated. Each batch used 1,100 passes for short audio, 6 for `long.webm`, 22 for `avc-aac.mkv` and 68 for the other inputs.

Compare packet counts, compressed byte counts and concatenated per-track SHA-256 digests across sequential JIT, indexed JIT, sequential Native AOT and ManagedCodecs. All thirteen inputs agreed across 14,072 packets. FFmpeg 6.1.1 stream copy verified the per-track payloads. For the six video inputs with WebM-compatible codecs, sequential copy into a non-seekable destination produced identical JIT and Native AOT files. FFprobe reported matching per-track PTS, flags and sizes. FFmpeg decoded the same video and audio before and after copying. AVC with AAC was checked for input only.

A separate `movie-two-audio.mkv` check produced 143 packets with both Mediana readers and 88 with the comparison iterator. All three Mediana payload hashes matched FFmpeg. This case is excluded from speed comparisons.

## MPEG Layer II and III on forward-only streams

Use the two MP3 recordings in the Matroska test directory and generate three additional inputs with FFmpeg.

```sh
ffmpeg -f lavfi -i 'sine=frequency=997:sample_rate=44100' -t 1.3 -c:a mp2 -b:a 192k mp2.mka
ffmpeg -f lavfi -i 'sine=frequency=250:sample_rate=48000' -t 1.5 -c:a libmp3lame -q:a 2 vbr.mka
ffmpeg -i vp8-opus.webm -itsoffset 0.1 -i mp2.mka -itsoffset 0.23 -i vbr.mka \
  -map 0:v -map 1:a -map 2:a -t 2.1 -c copy delayed.mkv
```

Register the Matroska reader and MP2 and MP3 decoders. For each audio stream use `MediaEngine.OpenAudioAsync` with its stream index and read to EOF. Sequential JIT, indexed JIT and sequential Linux x64 Native AOT returned identical interleaved float PCM, frame timestamps, sample counts and channel counts for all six tracks. Both MP3 discard padding and the two delayed audio tracks were included.

Compare the common samples with FFmpeg's `mp2float` and `mp3float` output. Maximum absolute error was below 7.2 × 10⁻⁷. Five tracks had identical sample counts. In `mp2.mka` the last BlockGroup has a BlockDuration of 20 ticks at 1 ms per tick. Mediana presents 882 samples at 44.1 kHz from the final frame. FFmpeg returns all 1,152 samples, producing 57,600 samples in total versus 57,330 in Mediana. The packet bytes match.
