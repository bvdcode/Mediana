# Native FLAC encoding and decoding

[Audio workloads](../../audio.md) · [Native FLAC API](../../../audio-guide.md#writing-native-flac)

Four complete FATE and FFmpeg Samples tracks cover signed16 stereo,
signed16 5.1, signed24 stereo and a 192 kHz input. Both encoders read
the same PCM WAVE for each track. FFmpeg independently decodes each
encoded file to the exact source samples. Mediana also decodes its
own files to those samples. FFprobe checks speaker layout, sample
rate, precision, packet clocks and the finalized STREAMINFO fields.

The writer records an explicit speaker mask. In the 5.1 test it
preserves the back-left and back-right positions from the WAVE source.
The shared frame sequence checks also serve Ogg. Encoding each of
these WAVE files into Ogg produced byte-identical results across the
two Mediana revisions. [FLAC speaker masks](https://www.rfc-editor.org/rfc/rfc9639.html#section-8.6.2)

## Encoding

Medians of five alternating fresh-process comparisons on logical CPU 2
of an Intel Core i5-12450H. Mediana uses .NET 11 Linux x64 Native AOT and
fixed FLAC prediction. FFmpeg 6.1.1 uses its native FLAC encoder at
level 5 with one thread and zero requested metadata padding. CPU includes
user and system time. Elapsed time includes process startup, reading PCM
and finalizing the file. Inputs and outputs are RAM-backed.

| Input | Samples / channel | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | File bytes FFmpeg / Mediana |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg Samples Dungeon, 44.1 kHz 16-bit stereo | 3,730,860 | 172.8 ms / 174.0 ms / 59.2 MB | 180.3 ms / 180.8 ms / 21.2 MB | 5,554,803 / 6,527,314 |
| FATE 48 kHz 24-bit stereo | 1,343,998 | 103.6 ms / 104.6 ms / 59.1 MB | 82.7 ms / 83.2 ms / 21.1 MB | 4,398,228 / 4,651,433 |
| FFmpeg Samples 44.1 kHz 16-bit 5.1 channel identification | 257,411 | 55.4 ms / 57.1 ms / 59.4 MB | 13.8 ms / 14.1 ms / 20.8 MB | 193,831 / 201,178 |
| FFmpeg Samples 192 kHz 24-bit stereo | 883,968 | 81.0 ms / 85.2 ms / 59.2 MB | 57.7 ms / 58.3 ms / 21.1 MB | 2,792,012 / 3,279,756 |

Decoded quality is identical. The size column reports the complete files.
Audio payload sizes are recorded separately in the output details.

## Decoding

Each pair decodes one native FLAC input to an entire interleaved S32LE file.
The FATE 24-bit, channel identification and 192 kHz tracks use the original
native corpus files. The Dungeon source is FLAC in Ogg. Its decode comparison
uses the native file from the Mediana encode. The input is identical for
both decoders. Every repetition produces the source PCM fingerprint.

| Input | FLAC file bytes | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Decoded S32LE bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg Samples Dungeon, 44.1 kHz 16-bit stereo | 6,527,314 | 100.4 ms / 101.2 ms / 55.8 MB | 113.7 ms / 114.3 ms / 20.7 MB | 29,846,880 |
| FATE 48 kHz 24-bit stereo | 4,399,749 | 64.8 ms / 65.7 ms / 55.0 MB | 60.9 ms / 61.3 ms / 20.7 MB | 10,751,984 |
| FFmpeg Samples 44.1 kHz 16-bit 5.1 channel identification | 196,397 | 37.0 ms / 37.8 ms / 55.6 MB | 13.9 ms / 14.2 ms / 20.7 MB | 6,177,864 |
| FFmpeg Samples 192 kHz 24-bit stereo | 2,901,817 | 53.8 ms / 54.6 ms / 54.9 MB | 39.7 ms / 40.4 ms / 20.7 MB | 7,071,744 |

[Measured runs](measurements.jsonl) · [Ranges](ranges.jsonl) ·
[Output validation](validation.jsonl) · [Source and output fingerprints](output-details.jsonl) ·
[Build and commands](metadata.json)

## Reproduction

Use the original track references and hashes in the output details. Prepare
PCM WAVE as signed16 for the 16-bit inputs and signed32 for the 24-bit
inputs. Run the encoding or decoding commands in the build metadata with
the recorded precision and CPU budget. Compare the full S32LE output
against the WAVE decoded to S32LE. For each encoded file, use FFprobe to
check the speaker layout, duration, packet PTS and frame lengths. Check the
STREAMINFO total and frame-size fields against those observations.
