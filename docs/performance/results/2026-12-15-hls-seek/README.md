# Deferred video seeks and on-demand HLS

[API guide](../../../hls-vod.md) · [Source digests](inputs.csv) · [Before and after](runs.csv) · [Paired runs](paired.csv) · [Transport bounds](segments.csv)

## Opening and seeking

Every trial creates a fresh reader over an immutable in-memory source. The first checkpoint
is after opening. The second includes opening, selection of a one-second video window,
finding the preceding key packet and reading its complete compressed payload.
The complete reader uses its full index for the same seek. All results are medians,
with elapsed times in microseconds and byte counts in bytes. Each read counts one call
to the underlying random-access source. No network or disk latency is included.

| Input and target | Revision | Open µs | Open calls | Open bytes | Total µs | Total calls | Total bytes | Live buffers | Managed allocations |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| MKV at 95 s | Before | 2734.7 | 8781 | 71061 | 2770.5 | 8782 | 135887 | 1083586 | 1115720 |
| MKV at 95 s | Window | 35.0 | 159 | 2745 | 145.9 | 591 | 71009 | 93770 | 132048 |
| AVI at 31 s | Before | 252.4 | 985 | 66188 | 260.2 | 986 | 130661 | 134105 | 152864 |
| AVI at 31 s | Window | 1.5 | 16 | 372 | 151.4 | 173 | 104525 | 154585 | 198240 |
| MP4 at 95 s | Before | 131.8 | 6 | 77180 | 194.3 | 7 | 142006 | 141950 | 157456 |
| MP4 at 95 s | Control | 158.7 | 6 | 77180 | 238.9 | 7 | 142006 | 141950 | 157456 |

Baseline `fd4204b9` and window implementation `c3f1a11b` used nine measured
trials after two warm-ups. MP4 used the unchanged full index with linear movie
timestamps. Elapsed time varied across processes even for that control. Live
buffers are `MediaBufferAllocator.AllocatedBytes` with the packet still owned.
Managed allocations use the difference in `GC.GetTotalAllocatedBytes(true)`.
These measurements exclude loading the file and do not measure process RSS.
Disposal returned the allocator balance to zero in every trial.

## Paired access modes

To isolate timing variation, the same executable alternated the complete reader,
the deferred reader and a deferred reader with 16 KiB read-ahead. Each mode ran
15 times after three warm-ups on CPU 4. The process used .NET 11 Release on
Ubuntu 24.04 x64, Intel Core i5-12450H, with `DOTNET_TieredCompilation=0`.

| Input | Mode | Open µs | Total µs | Calls | Bytes | Live buffers |
|---|---|---:|---:|---:|---:|---:|
| big.mkv | Complete | 2560.6 | 2579.5 | 8782 | 135887 | 1083586 |
| big.mkv | Window | 47.3 | 138.1 | 591 | 71009 | 93770 |
| big.mkv | Window with read-ahead | 81.7 | 295.5 | 186 | 3079938 | 110154 |
| annex.avi | Complete | 276.1 | 282.1 | 986 | 130661 | 134105 |
| annex.avi | Window | 2.1 | 108.5 | 173 | 104525 | 154585 |
| annex.avi | Window with read-ahead | 3.8 | 203.3 | 151 | 2520033 | 170969 |
| big.mp4 | Complete | 145.0 | 213.7 | 7 | 142006 | 141950 |

All three inputs contain 1280×720 AVC at 24 fps. The 120-second MKV and MP4
also contain AAC. The AVI is 40 seconds long. SHA-256 of the key packet matched
across access modes. AVI returned the key at 30 seconds. MKV recovered
92.020998528 s from the complete cadence and 92.021 s from the local cluster,
a difference of 1.472 µs. For a common decode clock across all segments use the
complete reader. AVI retained an extra 20 KiB for the video view and its workspace.
Read-ahead reduced request counts further at the expense of transferred bytes.

## HLS verification

A .NET 11 Linux x64 Native AOT application planned two-second MPEG-TS segments,
formatted playlists and requested each rendition in reverse order. FFmpeg 6.1.1
decoded each TS file independently and also read each media playlist. Per-frame
hashes in display order matched the inputs. The table counts frames once per
input. Compressed audio payloads also matched after removing transport framing.

| Input | Audio | Segments | Frames | Audio bytes |
|---|---|---:|---:|---:|
| annex-bf2.avi | — | 3 | 104 | — |
| length-bf2.avi | — | 3 | 104 | — |
| avc-mp3.avi | MP3 | 6 | 60 | 144576 |
| avc-aac-on-demand.mp4 | AAC | 6 | 60 | 96636 |
| avc-mp3-44.mp4 | MP3 | 4 | 36 | 115774 |
| aac.mkv | AAC | 6 | 60 | 96636 |
| mp2.mkv | MP2 | 6 | 60 | 192384 |
| mp3.mkv | MP3 | 6 | 60 | 96384 |
| video-mp3.mkv | MP3 | 2 | 192 | 64320 |

All 42 segments fit their individual bounds. Combined output was 10,020,400
bytes against 11,720,672 bytes of summed upper bounds. The two AVI packet layouts,
the MP4 fixtures and their MKV derivatives include B pictures. The fixture
`avc-aac-on-demand.mp4` also supplied the video for MKV with AAC copy, MP2 at
128 kbit/s and MP3 at 64 kbit/s, and Annex B AVI with MP3 at 96 kbit/s.

Separate managed runs used `aac.mkv`, `avc-aac-on-demand.mp4` and
`avc-mp3-44.mp4`. Each exercised AVC copy with AAC encoding, video resizing
to 32 pixels wide with audio copy, and both encoders together. FFmpeg decoded
audio and video in all 48 resulting segments and all nine playlists. Video frame
counts matched the input. Pixel equality was checked for the copied video.
That revision reported no hard size bound for these encodes.

## Six-second VOD on long and reordered inputs

The expanded set contains nine MKV and five AVI inputs. The full planner served
34 distinct segments across all 14 inputs, requesting the last segment first,
then the first and selected interior segments where available. FFmpeg decoded
6,449 video frames with per-frame checksums matching the originals. The cue
planner served 29 segments across all nine MKV inputs with 3,870 matching
frames. These sets overlap. The tests sampled long presentations and covered
all segments of the seven short MKV presentations.

### Time to plan

Each row is the median of three fresh .NET 11 Release processes over local files.
The timer includes reader setup and planning, before any segment is written.
Peak working set is measured through that checkpoint. Calls and bytes are
measured at the random-access source. Blocks count distinct 4 MiB regions touched.
The full reader used no read-ahead. The cue reader used 64 KiB windows.
For AC-3, discovering the input PCM format used a separate reader for the full
plan, included in time and memory but excluded from its I/O counters. The cue
plan shared the metered source. Eight-window trials ran separately.

| MKV bytes and audio | Mode | Time ms | Calls | Read bytes | Blocks | Peak MiB |
|---|---|---:|---:|---:|---:|---:|
| 1,570,570,798 AC-3 to AAC | Full | 3976 | 377769 | 4705220 | 375/375 | 126.8 |
| | Cues, one window | 177 | 6 | 393216 | 2/375 | 49.8 |
| | Cues, eight windows | 305 | 5 | 327680 | 2/375 | 49.7 |
| 536,279,049 AAC copy | Full | 584 | 29733 | 273362 | 128/128 | 63.2 |
| | Cues, one window | 87 | 2 | 74148 | 2/128 | 48.3 |
| | Cues, eight windows | 173 | 2 | 129033 | 2/128 | 48.1 |

Deferred requests read surrounding clusters and build local packet indexes.
After serving the last segment, requesting segment zero of the AC-3 input read
24,182,784 bytes with one window and 9,830,400 with eight. The complete index
needed 3,114,143 additional bytes. On the AAC input the corresponding amounts
were 4,849,664, 2,818,048 and 675,007 bytes. The AC-3 input produced 703
cue-based segments and 697 with recovered full-index cadence.

### Segment boundaries, size and playback

- With gap filling enabled, AC-3, Layer II and Layer III audio converted to
  AAC. A delayed track started at 1,500 ms in the input and both outputs.
  Correlation of decoded mono audio at 8 kHz found at most 0.125 ms absolute
  shift in four sampled intervals of the AC-3 input in each mode.
- The first mixed segment of the AC-3 input occupied 2,974,912 bytes against a
  computed upper bound of 3,085,268 bytes. All 36 measured MKV writes with
  known bounds fit, including runs with and without gap filling.
- Two 5472×3648 AVI inputs produced 1,953,459,120 and 456,999,424 bytes in
  their first copied segments. Each failed copy planning with a six-second
  maximum and separately with a 32 MiB maximum. An explicit 1280×720 fit
  produced 1080×720 AVC renditions of nine and eight segments. First segments
  were 2,632,188 and 523,016 bytes. First, middle and last segments decoded
  independently and each stayed within both limits.
- FFmpeg 6.1.1 decoded individual TS segments but missed keyframes on playlist
  input seeks. [FFmpeg 9a7b36b8](https://github.com/FFmpeg/FFmpeg/commit/9a7b36b8b84ec2ba21713f680bf566415fd24002)
  with the [HLS seek fix](https://github.com/FFmpeg/FFmpeg/commit/848fb754dd8a)
  returned video and audio at 12.25, 0 and 6.65 seconds on each of the seven
  short cue-based playlists.
