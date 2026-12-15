# HE-AAC whole-file decoding and startup

[Medians](measurements.csv) · [Individual runs](runs.csv) · [PCM checks and SHA-256 hashes](validation.csv) · [Reproduction](#reproduction)

Across nine HE-AAC files, complete warm decoding took **22–35% less time** than before. Mediana still took **6–19% longer** than ManagedCodecs. For 40 seconds of stereo music, elapsed time fell from 82.42 to 53.52 ms, against 47.86 ms for ManagedCodecs. All twelve test inputs retained identical Mediana PCM and timestamps.

On the nine HE-AAC inputs, ManagedCodecs allocated 12–27 times as many managed bytes per pass. Mediana's peak process working set was 46–50 MiB versus 54–56 MiB. These are measurements of newly opened sessions with warm code and pools. The [cold first frame](#cold-first-frame) has a different cost profile.

## End-to-end time

Each pass opens ADTS, decodes to EOF and disposes the session. Elapsed times are in milliseconds. Before is Mediana `c41e3b61`, after is `5904b428` and the peer is ManagedCodecs 0.19.0. Ratios below one in the last column favor Mediana. The last two rows use AAC-LC as a control for the common PCM writer.

| Input | Before | After | Peer | Before / after | After / peer |
| --- | ---: | ---: | ---: | ---: | ---: |
| sbr-mono.aac | 0.811 | 0.565 | 0.494 | 1.43× | 1.14× |
| speech-mono.aac | 48.985 | 38.201 | 33.211 | 1.28× | 1.15× |
| sbr-stereo.aac | 1.520 | 1.094 | 0.977 | 1.39× | 1.12× |
| attacks-stereo.aac | 39.594 | 27.925 | 23.647 | 1.42× | 1.18× |
| music-stereo.aac | 82.421 | 53.515 | 47.858 | 1.54× | 1.12× |
| ps.aac | 5.778 | 3.936 | 3.304 | 1.47× | 1.19× |
| attack-ps.aac | 56.451 | 38.859 | 35.166 | 1.45× | 1.11× |
| music-ps.aac | 91.897 | 60.232 | 52.474 | 1.53× | 1.15× |
| tonal.aac | 2.969 | 2.015 | 1.901 | 1.47× | 1.06× |
| lc-speech.aac | 8.394 | 8.601 | 8.566 | 0.98× | 1.00× |
| lc-attacks.aac | 9.181 | 9.079 | 9.894 | 1.01× | 0.92× |

The AAC-LC mono control took 2.5% longer than the earlier build, while the stereo control took 1.1% less time. The three process medians overlap for each comparison.

## CPU and memory

CPU is process CPU time in milliseconds per full pass. Peak is process peak RSS in MiB. Allocation is total managed allocation per pass in KiB, after warming up the pool. Each cell lists before / after / peer.

| Input | CPU (ms) | Peak (MiB) | Allocation (KiB) |
| --- | ---: | ---: | ---: |
| sbr-mono.aac | 0.81 / 0.57 / 0.49 | 46.16 / 46.30 / 53.79 | 21.45 / 21.45 / 311.43 |
| speech-mono.aac | 48.99 / 38.21 / 33.21 | 49.70 / 49.75 / 54.95 | 754.66 / 754.66 / 9291.88 |
| sbr-stereo.aac | 1.52 / 1.09 / 0.98 | 46.64 / 46.96 / 54.67 | 27.49 / 27.49 / 604.34 |
| attacks-stereo.aac | 39.60 / 27.92 / 23.64 | 46.73 / 47.00 / 55.17 | 273.43 / 273.43 / 6732.46 |
| music-stereo.aac | 82.42 / 53.53 / 47.86 | 48.64 / 48.75 / 55.01 | 562.09 / 562.09 / 15039.40 |
| ps.aac | 5.78 / 3.94 / 3.30 | 48.53 / 48.49 / 54.68 | 50.34 / 50.34 / 1231.91 |
| attack-ps.aac | 56.45 / 38.86 / 35.17 | 47.75 / 47.80 / 55.75 | 346.97 / 346.97 / 9051.22 |
| music-ps.aac | 91.90 / 60.12 / 52.53 | 48.79 / 48.87 / 54.29 | 542.96 / 542.96 / 14484.93 |
| tonal.aac | 2.97 / 2.02 / 1.91 | 47.55 / 47.69 / 55.29 | 32.82 / 32.82 / 832.61 |
| lc-speech.aac | 8.40 / 8.61 / 8.57 | 49.05 / 49.43 / 53.41 | 811.13 / 811.13 / 5651.87 |
| lc-attacks.aac | 9.18 / 9.08 / 9.86 | 47.16 / 47.13 / 53.97 | 436.71 / 436.71 / 6059.26 |

The parametric stereo decorrelator now stores 897 complex delay values instead of 2,024. This reduces the requested live state by 18,032 bytes per active PS decoder. A warmed pool can meet both requests from existing rentals, so this reduction need not appear as a managed allocation difference. QMF synthesis rotates the history index in the existing buffer. The high-frequency generator predicts only the source bands with active filtering. No input-specific selection is involved.

## Cold first frame

The first-frame operation includes first-use JIT work. HE-AAC v1 took 158–169 ms against 137–142 ms for ManagedCodecs. The two parametric stereo files were within 3% of the peer. On the AAC-LC speech control, first output took 117 ms versus 70 ms even though warm whole-file times differed by less than 1%. The signal-processing changes did not consistently reduce startup.

| Input | Before (ms) | After (ms) | Peer (ms) |
| --- | ---: | ---: | ---: |
| sbr-stereo.aac | 164.13 | 169.21 | 139.91 |
| music-stereo.aac | 166.09 | 165.17 | 142.27 |
| speech-mono.aac | 157.46 | 157.69 | 137.41 |
| ps.aac | 183.68 | 181.57 | 180.50 |
| music-ps.aac | 178.03 | 185.69 | 181.49 |
| lc-speech.aac | 122.58 | 116.99 | 70.08 |

## Output checks

Both decoders delivered 5,650 frames and 16,014,336 float samples across all channels. The [validation table](validation.csv) gives frame counts, samples per channel, input and PCM hashes, timestamp hashes, signal-to-noise ratio and maximum absolute error. PCM is interleaved little-endian float32 for verification. Each Mediana timestamp equals the cumulative sample count divided by the output rate. The hash covers the text lines `value numerator denominator samplesPerChannel` with LF line endings.

The new Mediana build matched the earlier build byte for byte on all twelve files. This held for x64 JIT, JIT with `DOTNET_EnableAVX=0`, JIT with `DOTNET_EnableHWIntrinsic=0` and a Linux x64 Native AOT executable. The native executable used the same Mediana APIs without the comparison packages. A separate pass checked the two decoders against FFmpeg 6.1.1 with `ffmpeg -v error -xerror -i input.aac -c:a pcm_f32le -f f32le -`. For mono, add `-af 'pan=mono|c0=c0'`. SNR in dB is ten times the base-ten logarithm of reference energy divided by squared error energy, with no delay adjustment or gain matching.

One exception is the [phase and resolution control](../../../../tests/Mediana.Tests/Data/AacPs/README.md). Its reference is the decompressed `parameters.f32le.gz` with the documented mathematical corrections. Mediana scored 103.88 dB and ManagedCodecs 14.17 dB on this control. Its raw measurements are retained separately from speed comparisons. On the other HE-AAC files the two decoders have different rounding and reconstruction errors. Mediana's SNR against FFmpeg ranged from 63.70 to 122.44 dB. The lowest value was on the tonal phase signal.

## Reproduction

Use Release .NET 11.0.100, runtime 11.0.0 with runtime async on Linux x64. The measurement host was an Intel Core i5-12450H. Pin separate processes to logical CPUs 2 and 4, with `DOTNET_PROCESSOR_COUNT=2` and `DOTNET_TieredCompilation=0`. Use the [ADTS session benchmark procedure](../2026-12-15-aac-files/README.md#reproduction) with the same preloaded read-only memory stream, array pool and new session for each pass. The peer uses ManagedCodecs.Containers and ManagedCodecs.Aac 0.19.0. Consume the first sample of each frame in each decoder's native layout. Conversion of planar output to interleaved PCM for comparison runs outside the timer.

For each warm process, run one warmup batch with the repetition count in the CSV, collect garbage and take the median of five timed batches. Measure `first` in a fresh process without warmup, including session creation and one decoded frame, excluding launch, file loading and engine registration. Shuffle all 54 combinations for three rounds and take the median independently for elapsed time, process CPU, total managed bytes allocated per pass and process peak working set. The working set includes runtime and input memory. The packet byte column is unused in these decode runs. Durations in the CSV are microseconds. Peak memory is in MiB.

The five short inputs come from [SBR](../../../../tests/Mediana.Tests/Data/AacSbr/README.md) and [parametric stereo](../../../../tests/Mediana.Tests/Data/AacPs/README.md). Generate the seven continuous streams in an empty directory, setting `data` to the repository's `tests/Mediana.Tests/Data` directory. Use FFmpeg 6.1.1 and fdkaac 1.0.0 with FDK AAC 2.0.3 for this fixture preparation only. The longer signals loop the named source clips. Their durations cover many state transitions and do not represent independent recordings.

```sh
cp "$data/AacSbr/transients-mono.aac" sbr-mono.aac
cp "$data/AacSbr/transients-stereo.aac" sbr-stereo.aac
cp "$data/AacPs/transients.aac" ps.aac
cp "$data/AacPs/parameters.aac" "$data/AacPs/tonal.aac" .
make_stream() {
  ffmpeg -y -v error -stream_loop -1 -i "$data/$2" -t "$7" -ar "$3" -ac "$4" -c:a pcm_s16le audio.wav
  fdkaac -S -b "$6" -p "$5" -f 2 -o "$1.aac" audio.wav
}
make_stream speech-mono Flac/mono-speech.flac 48000 1 5 32000 45
make_stream music-stereo Waveform/music.wav 44100 2 5 64000 40
make_stream attacks-stereo Aac/window-switch.wav 32000 2 5 40000 24
make_stream music-ps Waveform/music.wav 48000 2 29 32000 36
make_stream attack-ps Aac/channel-budget.wav 44100 2 29 28000 24
ffmpeg -v error -stream_loop -1 -i "$data/Flac/mono-speech.flac" -t 25 -ar 48000 -ac 1 -c:a aac -aac_pns 0 -b:a 96k -f adts lc-speech.aac
ffmpeg -v error -stream_loop -1 -i "$data/Aac/window-switch.wav" -t 15 -ar 44100 -ac 2 -c:a aac -aac_pns 0 -b:a 160k -f adts lc-attacks.aac
```
