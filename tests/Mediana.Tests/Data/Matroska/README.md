# Matroska fixtures

`opus-mono.webm` is a 97 Hz mono tone with Opus pre-skip and final
DiscardPadding. FFmpeg decodes 48,816 samples at 48 kHz.

```sh
ffmpeg -v error -f lavfi -i 'sine=frequency=97:sample_rate=48000:duration=1.017' \
  -c:a libopus -b:a 32k -frame_duration 20 opus-mono.webm
```

`flac-offset.mka` starts at 137 ms and yields 11,157 mono samples at 44.1 kHz.
`vorbis-mono.webm` contains the same 97 Hz tone with Vorbis block transitions;
FFmpeg decodes 45,632 mono samples at 44.1 kHz.

```sh
ffmpeg -v error -itsoffset 0.137 -f lavfi -i 'sine=frequency=97:sample_rate=44100:duration=0.253' \
  -c:a flac flac-offset.mka
ffmpeg -v error -f lavfi -i 'sine=frequency=97:sample_rate=44100:duration=1.017' \
  -c:a libvorbis vorbis-mono.webm
```

`avc-aac-attachment.mkv` copies the authored AVC/AAC streams from
`../Mp4/avc-aac.mp4` and attaches `../Metadata/cover.png`, without re-encoding.
The video is 64 by 48 pixels. The attachment is declared as `image/png` and
retains the filename `cover.png`.

Creation with FFmpeg 6.1.1:

```sh
ffmpeg -v error -i tests/Mediana.Tests/Data/Mp4/avc-aac.mp4 \
  -map 0 -c copy -map_metadata -1 -metadata title='Matroska stream-copy fixture' \
  -attach tests/Mediana.Tests/Data/Metadata/cover.png \
  -metadata:s:t:0 mimetype=image/png -metadata:s:t:0 filename=cover.png \
  -f matroska tests/Mediana.Tests/Data/Matroska/avc-aac-attachment.mkv
```

The committed file is 19,043 bytes, SHA-256
`63f999ab20fc744304bbcb45b5287eb50a94420df5f6b816f2ef19896e5de87c`.
Matroska UIDs make regenerated files differ. The EBML header ends at byte 40;
EBMLVersion is 1, DocTypeVersion is 4 and DocTypeReadVersion is 2.
The internal header tests inspect that header without reading the Segment.

`avc-aac-attachment.packets.json` contains independent FFprobe packet sizes,
SHA-256 payload hashes, stored positions, key flags and presentation timestamps
for all 84 video/audio packets. The separately reported attached PNG is excluded
from that media packet list.

## Attachment reference

The PNG attachment has FileUID `13717314701664214952`, FileData offset 600 and
1,236 bytes. Its SHA-256 is
`3d20a35d9ff0be4e351b4545cb78c74647b095c04f2192db029d24092609ce9e`, matching
the original `../Metadata/cover.png`. FFprobe 6.1.1 reports it as stream 2 with
`codec_type=video` and `attached_pic=1`; it is not a timed Matroska TrackEntry.
Original bytes can be independently recovered without re-encoding:

```sh
ffmpeg -v error -nostdin -i avc-aac-attachment.mkv \
  -map 0:v:1 -c copy -frames:v 1 -f image2 cover.png
```

The attachment tests retain every byte and native declaration, read all 84 timed
packets after extraction, and check cursor preservation and buffer lifetime.
Synthetic cases include an empty file, arbitrary filenames and media types,
missing/duplicate fields, all read/count/text/metadata limits, pending cancellation
and a deferred 3 GiB FileData range. Independently calculated zlib CRC-32 values
are `0xB2CB61AF` for the four-field AttachedFile payload and `0x11C16983` for its
complete master inside Attachments.

## AAC lacing

`aac-lace-xiph.mka`, `aac-lace-ebml.mka` and `aac-lace-fixed.mka` contain three
AAC access units in one SimpleBlock using the named lacing mode.
`aac-lace-group-ebml.mka` places the three units in a BlockGroup with an explicit
64-tick BlockDuration. The audio is mono, 48 kHz, using the original authored
AAC configuration and payloads. The retained track number is 2; the track's
FlagLacing is explicitly set to 1. The fixed-size variant repeats the first
192-byte unit three times. Each document declares a 1 ms TimestampScale.

The files contain an EBML header, Segment Info, one audio TrackEntry and one
Cluster. The Cluster timestamp and block-relative timestamp are zero. Each
`.packets.json` records the file SHA-256 and three independent packet hashes.
FFprobe 6.1.1 recovers every unit exactly; FFmpeg fully decodes all four files to
3,072 mono Float32 samples. Xiph, EBML and BlockGroup variants decode identically.

The block timestamp applies to the first laced frame. Subsequent timestamps
require track/codec timing; the framing tests check the stored timestamp and all
payload boundaries rather than assigning per-frame timestamps from the framing
alone. Eight-byte signed lace differences and the normative all-one VINT values
are also covered by synthetic framing tests.

## Metadata references

Each `.metadata.json` records the input SHA-256, native Info and TrackEntry
declarations, codec-private ranges and hashes, and FFprobe 6.1.1 stream facts.
The five documents contain six timed tracks. The PNG attachment is excluded
from that count and remains distinct from a video TrackEntry. Native track
numbers and UIDs retain their original values and declaration order.

The independently inspected values cover timestamp units, declared duration,
track defaults, codec identifiers, dimensions, audio parameters and configuration
payloads. Synthetic metadata tests additionally exercise field ordering, empty
defaults, UUID byte order, date precision, cropping, limits and cancellation.
The streamed CRC vector has 9,033 payload bytes and checksum `0x468261E0`,
independently calculated with zlib; every chunk partition must retain that value.

## Clock references

`clock-vectors.json` contains 1,645 independently calculated clock expressions.
Python's `fractions.Fraction.from_float` interprets the exact IEEE 754 value of
each track scale. The reference evaluates
`cluster * segment_scale + relative * track_scale * segment_scale - codec_delay`
plus any rational contiguous-frame offset, then rounds once to the nearest
nanosecond, choosing the even integer at a tie. Track-duration references apply
the same exact scale and rounding. A null result marks an expected rejection
outside the signed 64-bit nanosecond range.

The binary64 track scale is stored as sixteen hexadecimal digits, avoiding decimal
serialization differences. The vectors cover signed and unsigned boundaries,
subnormal and maximum finite scales, adjacent values around one, positive and
negative half-nanosecond ties, cancellation of large codec delays, and 256 AAC
frame offsets at 44.1, 48, 7.35 and 96 kHz. Four hundred additional cases use
Python's deterministic random seed 9559. Clock tests and real-file packet-clock
comparisons run in both managed and Native AOT builds.

## Complete packet decoding

`mp3-padding.mka` contains six 48 kHz Layer III frames. The last BlockGroup
discards 20,979,167 ns (1,007 samples). FFmpeg decodes 5,905 mono samples.

```sh
ffmpeg -v error -f lavfi -i 'sine=frequency=103:sample_rate=48000:duration=0.1' \
  -c:a libmp3lame -write_crc32 0 mp3-padding.mka
```

`mp3-low-rate.mka` stream-copies the authored MPEG-2.5 mono track from
`../Mp3/mono-low-rate.mp3`, preserving all 82 Layer III frames:

```sh
ffmpeg -v error -nostdin -i tests/Mediana.Tests/Data/Mp3/mono-low-rate.mp3 \
  -map 0:a:0 -c copy -map_metadata -1 mp3-low-rate.mka
ffprobe -v error -show_packets -show_streams -show_data_hash sha256 \
  -of json mp3-low-rate.mka > mp3-low-rate.external.json
```

`decode-references.json` records complete input, compressed reference and PCM
SHA-256 values for all six files. Each independent float32 little-endian audio
reference is produced by FFmpeg 6.1.1 with the following command, then stored
with gzip timestamp zero. The Xiph, EBML and BlockGroup inputs share identical PCM.

```sh
ffmpeg -v error -nostdin -i input.mka -map 0:a:0 \
  -c:a pcm_f32le -f f32le output.f32le
```

Managed and Native AOT checks read all 178 packets in physical order and through
independent reverse per-track access. Their payload hashes match the independent
references. First-in-block PTS values match the declared external time base;
later AAC lace timestamps use exact 1024-sample intervals before nanosecond
rounding. FFprobe's coarse inferred lace timestamps are not used as sample clocks.

All eight AVC pictures match `../Mp4/avc-aac.sequence.yuv` exactly, including
presentation order and time. MP3 PCM matches the independent reference within
`2e-6`. AAC packets are inspected for PNS; deterministic PCM uses the same
pointwise tolerance, while PNS uses the existing six-percent per-channel block
energy bound and finite-sample checks. Every AAC output byte also matches
decoding the corresponding original MP4 access units, including repeating the
first unit for the fixed-size lace.

The three repeated PNS units differ from the independent decoder by about
0.2622 percent in total energy. This result does not meet the separate
0.1-percent whole-sequence bound used by the existing longer AAC quality fixtures;
those existing checks retain their original bounds. This container integration
check establishes packet and decode-path identity, not complete AAC quality.

`movie-two-audio.mkv` contains synthetic H.264 video at 24000/1001 fps and
separate English and Russian mono tones on 48 kHz and 44.1 kHz sample clocks.
It exercises language selection, AAC priming and track ordering during MP4 export.

```sh
ffmpeg -f lavfi -i testsrc2=s=160x90:r=24000/1001:d=1.25 \
  -f lavfi -i sine=f=440:r=48000:d=1.2 -f lavfi -i sine=f=990:r=44100:d=1.25 \
  -map 0:v -map 1:a -map 2:a -c:v libx264 -threads 1 -g 8 -c:a aac \
  -metadata:s:a:0 language=eng -metadata:s:a:1 language=rus movie-two-audio.mkv
```

`mpeg2-pcm.mkv` has 12 MPEG-2 pictures including B-pictures, and
7,680 samples of 16-bit big-endian PCM audio at 16 kHz.

```sh
ffmpeg -f lavfi -i testsrc2=s=64x48:r=25:d=0.48 -f lavfi -i sine=frequency=637:sample_rate=16000:duration=0.48 -c:v mpeg2video -bf 2 -g 6 -threads 1 -c:a pcm_s16be mpeg2-pcm.mkv
```

`avc-unknown-display-unit.mkv` contains eight AVC frames, Matroska DisplayUnit 4
and no declared display dimensions.

```sh
ffmpeg -f lavfi -i testsrc2=size=64x48:rate=12 -vf setsar=0 -frames:v 8 -c:v libx264 -preset veryfast -threads 1 -pix_fmt yuv420p -an -map_metadata -1 avc-unknown-display-unit.mkv
```
