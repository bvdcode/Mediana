# AAC file input and decoding

[All measurements](measurements.csv) · [ADTS API](../../../adts-reading.md) · [Measurements and methodology](#reproduction)

HE-AAC stereo in ADTS fell from 5.23 to 1.43 ms per file. Parametric stereo fell from 27.24 to 5.57 ms. ManagedCodecs still finished in 0.99 and 3.22 ms respectively. The optimized decoder took 1.44–1.73 times the peer's elapsed time across six HE-AAC files with comparable output. The separate resolution and phase control is discussed below.

AAC-LC took less time than ManagedCodecs on 15 of 17 files. The two mono speech encodings took 1.9–2.3% longer. Full AAC-LC decode times moved in both directions compared with earlier Mediana. The clearest improvements there were smaller packet allocations and faster indexed ADTS packet reads.

## Whole-file results

Elapsed times are in microseconds. Before is Mediana `595fe780`, after is `fefe7cfa`, and the peer is ManagedCodecs 0.19.0. An after / peer ratio below one favors Mediana. Dashes mark inputs rejected before opening by the earlier Mediana. Inputs include remuxes of the same coded audio and three tagged copies, so the counts describe files, not independent signals.

| Input | Before | After | ManagedCodecs | Before / after | After / peer |
| --- | ---: | ---: | ---: | ---: | ---: |
| sbr-mono.aac | 2561.8 | 800.9 | 490.8 | 3.20× | 1.63× |
| sbr-stereo.aac | 5234.8 | 1431.6 | 992.7 | 3.66× | 1.44× |
| sbr-mono.m4a | 2631.4 | 741.0 | 467.6 | 3.55× | 1.58× |
| sbr-stereo.m4a | 5466.8 | 1440.5 | 957.5 | 3.80× | 1.50× |
| ps.aac | 27237.6 | 5566.4 | 3215.3 | 4.89× | 1.73× |
| tonal.aac | 14272.1 | 2936.1 | 1764.8 | 4.86× | 1.66× |

| Input | Before | After | ManagedCodecs | Before / after | After / peer |
| --- | ---: | ---: | ---: | ---: | ---: |
| attacks.aac | 8988.2 | 9335.9 | 9759.7 | 0.96× | 0.96× |
| attacks.m4a | 9216.1 | 9155.4 | 9981.6 | 1.01× | 0.92× |
| lc-mono-48.aac | 120.2 | 120.8 | 163.6 | 1.00× | 0.74× |
| lc-mono-48.m4a | 125.6 | 129.3 | 164.5 | 0.97× | 0.79× |
| lc-pns-48.aac | 172.7 | 168.6 | 216.2 | 1.02× | 0.78× |
| lc-pns-48.m4a | 183.2 | 174.9 | 215.3 | 1.05× | 0.81× |
| lc-stereo-44.aac | 168.4 | 164.4 | 225.3 | 1.02× | 0.73× |
| lc-stereo-44.m4a | 174.4 | 168.2 | 225.3 | 1.04× | 0.75× |
| mono.aac | 8452.2 | 8639.1 | 8441.4 | 0.98× | 1.02× |
| mono.m4a | 8562.7 | 8806.6 | 8640.9 | 0.97× | 1.02× |
| multi.aac | — | 9257.3 | 9897.8 | — | 0.94× |
| noise.aac | 13773.2 | 13895.0 | 15562.2 | 0.99× | 0.89× |
| noise.m4a | 13845.1 | 13798.5 | 15602.4 | 1.00× | 0.88× |
| speech.aac | 33488.0 | 34185.2 | 35780.9 | 0.98× | 0.96× |
| speech.m4a | 33369.7 | 34384.4 | 36146.1 | 0.97× | 0.95× |
| tagged.aac | — | 9284.5 | 10431.4 | — | 0.89× |
| trailer.aac | — | 9417.8 | 10057.3 | — | 0.94× |

The optimized synthesis combines the zero-filled half of the Fourier input with the first transform stage. The analysis and synthesis windows process adjacent bands together with `Vector<double>`. SBR prediction and stereo reconstruction use direct products on finite complex samples. Adjacent hybrid bands with the same signed parameter share their interpolated mixing coefficients.

Across the 24 warm full-file comparisons, Mediana used 3.9–16.1% of the peer's managed allocation volume and 85.1–98.1% of its process peak RSS. For the 51-frame parametric stereo file the wall and CPU figures were both 5.57 ms, with 51,552 bytes allocated and a peak RSS of 48.50 MiB. ManagedCodecs used 3.22 ms, 1,261,480 bytes and 54.62 MiB. The CSV includes CPU, elapsed time, peak RSS, allocations, rates, channels and sample counts for each run configuration.

## Container costs

The 60-second speech input contains 2,585 packets. Opening ADTS on a memory stream fell from 148.84 to 120.43 µs and from 264,043 to 133,032 allocated bytes. The borrowed-memory source took 69.90 µs. The peer opened it in 43.09 µs. Opening M4A took 17.76 µs versus 55.04 µs for the peer.

Opening and reading every ADTS packet without decoding fell from 849.85 to 717.49 µs, or 625.70 µs with borrowed memory. The peer took 413.62 µs. M4A packet reads fell from 759.97 to 708.94 µs versus 436.15 µs. The first decoded frame in a cold process took 128 versus 75 ms for ADTS and 210 versus 111 ms for M4A. Container startup, packet throughput and cold decoding remain separate performance targets.

## Audio and seeking checks

[Source and output hashes](inputs.csv) · [Packet and PCM checks](validation.csv) · [Seek checks](seeking.csv) · [Stereo checks](stereo.csv)

Across 22 files, Mediana and ManagedCodecs returned matching concatenated packet hashes, rates, channel counts and 13,322 frames with 13,759,488 samples per channel summed across inputs. Mediana timestamps started at zero and advanced by the decoded sample count. PCM and timestamps were byte-identical on all 24 files between `5e398a41`, the optimized Release build, the optimized build with `DOTNET_EnableHWIntrinsic=0` and Linux x64 Native AOT. This check includes two extra parametric stereo signals.

The independent reference used FFmpeg 6.1.1 float32 output. For M4A, `-ignore_editlist 1` keeps the same coded timeline, including priming and padding. For the [mono SBR signal](../../../../tests/Mediana.Tests/Data/AacSbr/README.md), select the first output channel with `-af 'pan=mono|c0=c0'`. The AAC-LC peak absolute difference without perceptual noise substitution was below 0.0000002. The [PNS check](../../../../tests/Mediana.Tests/Data/Aac/README.md) compares noise energy. The complete signal differed by 0.000002% and the worst channel block by 4.87% or less.

For each file, seek to output samples 0, half plus 18, last, 4803, three quarters plus 5, 1 and half plus 18 again. All 154 returned frames covered their targets. Repeating the same target gave identical PCM. Of those frames, 136 matched continuous decoding exactly. Differences on 10 PNS and 8 SBR or stereo requests reflect the decoder history at restart. For SBR and stereo, restarting FFmpeg from the same compressed packet gave a peak absolute difference below 0.000042. The largest difference from uninterrupted playback was 0.592 on parametric stereo. Clients needing continuity across successive intervals should keep the decoder running.

The [parametric stereo fixtures](../../../../tests/Mediana.Tests/Data/AacPs/README.md) distinguish the ordinary FFmpeg reference from the separate control for changes in resolution and phase. On `tonal.aac`, Mediana achieved 63.70 dB and ManagedCodecs 72.20 dB against the reference. On `parameters.aac`, the corresponding values against the separate control were 103.88 and 14.17 dB. Throughput for that file appears only in the raw measurements because the outputs differ materially.

## Reproduction

Use Linux x64, .NET SDK 11.0.100 and runtime 11.0.0 with runtime async in Release. The host was an Intel Core i5-12450H. Pin each process to logical CPUs 2 and 4, with `DOTNET_PROCESSOR_COUNT=2` and `DOTNET_TieredCompilation=0`. The results describe this environment only.

Load the file into memory before timing. Register `AdtsReaderFactory`, `Mp4ReaderFactory` and `AacDecoderFactory` and use a shared array pool through `MediaBufferAllocator.FromArrayPool`. Pass a `RandomAccessStreamByteSource` over a read-only memory stream to `MediaEngine`. The `memory` rows use a borrowed `ReadOnlyMemoryByteSource` instead. The `pipe` rows use a forward `StreamByteSource`. ManagedCodecs.Containers and ManagedCodecs.Aac 0.19.0 use the known-format `AdtsDemuxer` or `Mp4Demuxer` on the same bytes and an `AacDecoder` built from the audio stream.

Open a new session on every pass. The `open` operation disposes the new container immediately. The `packets` operation reads to EOF without decoding. For `pcm`, use `OpenAudioAsync` and read frames to EOF, or feed all demuxed packets to the peer decoder. Consume the first sample of each output, release all owned frames and dispose the session. Timing excludes transcoding between planar and interleaved layouts. Verification interleaves the peer PCM separately. The `first` operation times opening and decoding one frame in a fresh process, excluding process launch, input loading and engine registration.

Each warm process performs up to ten warmups, one per repetition in a batch, runs a full collection and times five batches. Use the repetition counts in the CSV. The cold operation uses a single pass without warmup. Report the median of three process medians for each metric with shuffled order. Measure elapsed time with `Stopwatch`, CPU with `Process.TotalProcessorTime`, managed allocation with `GC.GetTotalAllocatedBytes(true)` and process peak RSS with `Process.PeakWorkingSet64`. RSS includes the runtime and input, and is not a per-pass allocation figure.

Use the [AAC-LC](../../../../tests/Mediana.Tests/Data/Aac/README.md), HE-AAC and parametric stereo fixtures above. Remux M4A to ADTS with `ffmpeg -i source.m4a -c copy -f adts output.aac`. For the four longer inputs, run the following commands from the repository root in a fresh checkout with FFmpeg 6.1.1.

```sh
data=tests/Mediana.Tests/Data
ffmpeg -stream_loop -1 -i "$data/Flac/mono-speech.flac" -t 60 -ar 44100 -ac 2 -c:a aac -b:a 128k -aac_pns 0 speech.m4a
ffmpeg -stream_loop -1 -i "$data/Flac/mono-speech.flac" -t 25 -ar 48000 -ac 1 -c:a aac -aac_pns 0 -b:a 96k mono.m4a
ffmpeg -stream_loop -1 -i "$data/Aac/window-switch.wav" -t 15 -ar 44100 -ac 2 -c:a aac -aac_pns 0 -b:a 160k attacks.m4a
ffmpeg -f lavfi -i 'anoisesrc=d=25:sample_rate=48000:a=0.4:color=pink:seed=12[l];anoisesrc=d=25:sample_rate=48000:a=0.3:color=white:seed=34[r];[l][r]amerge' -c:a aac -b:a 192k -aac_pns 0 noise.m4a
ffmpeg -i attacks.m4a -c copy -f adts -write_id3v2 1 -write_apetag 0 -metadata title="Test 音 • Аудио" -metadata artist=Mediana tagged.aac
```

For `multi.aac`, prepend another copy of the ID3v2 prefix to `tagged.aac`. For `trailer.aac`, append the ASCII bytes of `TAGTitle` followed by 120 zeros to `tagged.aac`. All three have the same audio as `attacks.aac`.
