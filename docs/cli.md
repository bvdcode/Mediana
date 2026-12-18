# Command-line guide

[Documentation](README.md)

Inspect, convert and extract media with the standalone Mediana executable.

- [Installation](#installation)
- [Common commands](#common-commands)
- [Output files and overwrite](#output-files-and-overwrite)
- [Conversion options](#conversion-options)
- [Logging and exit codes](#logging-and-exit-codes)
- [PDF previews](#pdf-previews)
- [Updating](#updating)

## Installation

Each publishing run attaches standalone Native AOT command-line executables to the
[GitHub release](https://github.com/bvdcode/Mediana/releases). Download the executable
for your operating system and processor. No .NET SDK, .NET runtime or FFmpeg
installation is needed.

| Download | Platform |
| --- | --- |
| `Mediana-<version>-linux-x64` | Linux x64 (glibc), built on Ubuntu 24.04 |
| `Mediana-<version>-win-x64.exe` | Windows x64 |
| `Mediana-<version>-osx-arm64` | macOS on Apple Silicon, built on macOS 15 |

Rename the downloaded file to `mediana` (`mediana.exe` on Windows).
On Linux/macOS, make it executable with `chmod +x mediana`.

Optional archives include the same executable, the project README and the MIT license.

| Archive | Platform | Executable |
| --- | --- | --- |
| `Mediana-<version>-linux-x64.tar.gz` | Linux x64 (glibc), built on Ubuntu 24.04 | `mediana` |
| `Mediana-<version>-win-x64.zip` | Windows x64 | `mediana.exe` |
| `Mediana-<version>-osx-arm64.tar.gz` | macOS on Apple Silicon, built on macOS 15 | `mediana` |

Each executable and archive has a matching `.sha256` checksum file. For Linux,
use Ubuntu 24.04 or a compatible newer glibc distribution; the executable does not
target Alpine.

## Common commands

From the download or extraction directory on Linux/macOS:

```sh
./mediana --help
./mediana -i audio.mp3
./mediana probe artwork.svg
./mediana cover audio.mp3 cover.png
./mediana -i audio.mp3 out.wav
./mediana -i video.mp4 audio.mp3
./mediana -i photo.heic out.png
./mediana -i photo.heic out.webp
./mediana -i artwork.svg out.webp --image-compression Lossy --quality 80
./mediana -i sticker.tgs animation.webp --animate
./mediana -i artwork.svg out.png
./mediana -i report.pdf page.png --page 1
./mediana -i input.mp4 frame.png --time-ms 250
./mediana -i input.mp4 ready.mp4
./mediana -i input.mkv ready.mp4 --video-codec H264 --video-quality 20 --audio-bit-rate 128000
./mediana -i input.mp4 output.ts
./mediana -i input.mp4 encoded.ts --video-codec H264 --video-only --qp 26
./mediana -i input.mp4 small.ts --video-codec H264 --video-only --width 640 --height 360
./mediana -i input.mp3 audio.ts --audio-codec Aac --audio-bit-rate 128000
./mediana -i input.m4a stereo.ts --audio-codec Aac --audio-channels 2
./mediana probe mp4 input.mp4
./mediana hls create input.mp4 output-hls --audio-stream 1
```

`mediana -i input` inspects media when no output path is supplied, using the same
operation as `mediana probe input`. Detection uses file contents. Containers report
streams and declared metadata; PNG, JPEG, SVG, HEIF, JPEG 2000, JBIG2, PDF, DOCX and TGS/Lottie report
image, first-page or animation-canvas dimensions without rendering. PDF and DOCX dimensions
are points (1/72 inch); animation metadata includes duration and frame rate. Image
inspection reads bounded input and does not decode pixel data. Conversion options
require an output path.

For a self-contained classic MP4, the default MP4 output copies all tracks and
metadata and places the movie index before the media data for progressive
download. This includes subtitles and preserves compressed packets. Fragmented
input and external media references are outside the relocation path.
For other supported inputs, including fragmented MP4, automatic MP4 output
uses the same track selection as [MediaFile.ConvertAsync](automatic-files.md).
It chooses copy or encoding independently for video and audio. Use
`--video-codec Copy` or `-map 0 -c copy` to require whole-file relocation.

With `--video-codec H264`, MP4 output encodes the first video track to 8-bit
4:2:0 and each available audio track to AAC-LC. Use `--stream` to select a
different video or `--video-only` to omit audio. Mono and stereo retain their
channel count. Surround sources are mixed to stereo with a warning. The default
AAC bit budget is 128000 bits/s per track. If it exceeds the AAC-LC frame
capacity for the output sample rate and channel count, the CLI uses the
largest representable budget and reports the change. The managed encoder's adaptive
`--video-quality` scale is 0–51, lower for finer quantization, with a default
of 20. It uses six-frame lookahead and has its own quality/size curve.
For Matroska PCM, integer samples may be 8, 16, 24 or 32 bits in either byte
order, and IEEE floating-point samples may be 32 or 64 bits in little-endian
order. During downmix the CLI interprets unassigned three-, five- and
six-channel layouts as 2.1, 5.0 and 5.1 respectively and logs the assumed
speaker order. Decoding PCM through the library preserves the original
channels. Applications can opt into the same assumption for movie transcoding
with `MovieTranscodeOptions.AssumeConventionalSurroundOrder`.

The following single-input FFmpeg spellings also select these operations:

```sh
mediana -i "input.mp4" -map 0 -c copy -movflags +faststart "ready.mp4"
mediana -i "input.mkv" -map 0:V:0 -map "0:a?" -c:v libx264 -pix_fmt yuv420p -crf 20 -c:a aac -profile:a aac_low -b:a 128k -movflags +faststart "ready.mp4"
```

`0:a?` includes every audio track that exists and permits a silent movie.
`-c:v libx264` selects Mediana’s managed H.264 encoder. `-crf` selects its
adaptive quality setting, with a different bitrate and quality curve from x264.

The CLI fits odd picture dimensions to even 4:2:0 dimensions, preserves
declared display aspect through pixel aspect ratio and reports the new size.
YUV sources with unspecified range use limited range with a warning.

The MP4 writer spools the encoded payload to a temporary file so the final
index can precede the media even on sequential output streams.

CLI inspection, audio/video conversion and HLS commands use shared resource
settings without fixed megabyte or megapixel budgets. Individual buffers must
fit the runtime's managed-array length, and processing
requires enough available memory. Library applications can configure input,
pixel and allocation budgets for their own workloads.

`mediana cover input output --index N` extracts original picture bytes from MP3,
FLAC or MP4/M4A metadata. Detection uses input contents, and indices follow
container order; no preference for the front or largest cover is applied. The
output path does not select an image encoder. External picture references are
reported without fetching or writing them as images. `cover mp3`, `cover flac`
and `cover mp4` use the same operation and require their named container.

`mediana cover select input output` searches attachments and picture tags by
registered image signatures, preserving the selected image's original encoding.
`--first Picture` gives picture tags priority. Names and MIME declarations do not
select the image. The [container image API](container-images.md) exposes the
same explicit ordering, bounded prefix reads and owned payloads to applications.

## Output files and overwrite

On Windows, use `./mediana.exe` in PowerShell with the same arguments.
The MP4 probe lists stream indices; use the appropriate video/audio indices in
the HLS, preview and audio commands. Omit `--audio-stream` for `hls create` without
audio; use explicit `--video-only` for `hls encode` without audio. Output parent
directories must already exist. Interactive file commands ask before replacing an
existing output, with No as the default. `--overwrite` permits file replacement;
`-y` / `--yes` answers Yes to all confirmation prompts. Redirected input requires
one of these options to replace a file. File output is staged beside the destination
and published only after successful processing; cancellation or failure preserves
the previous file. HLS output directories must be new.

```sh
mediana -i audio.mp3 out.wav --overwrite
mediana -y -i audio.mp3 out.wav
```

TS stream copy accepts supported MP4/MOV AVC/AAC/MP3 tracks and native MPEG-1/2
Layer III files. MP4-to-HLS copies the supported AVC/AAC/MP3 tracks without re-encoding. PCM export
supports WAVE/AIFF PCM, FLAC, MP3 and the supported AAC-LC subset in MP4/M4A. It writes raw,
native-endian interleaved samples without a WAVE header and prints the sample
format, channel layout and sample rate. Video previews require a supported video codec and color configuration. `--video-codec H264` selects fixed-QP I/P video
encoding to TS. Inputs without audio need no audio-selection option. If audio is
present, this command requires `--video-only` to explicitly omit it; combined video
encoding and audio output is available through `hls encode`. `--audio-codec Aac`
selects audio-only AAC-LC encoding to TS; see [audio encoding contracts and limits](aac-encoding.md).
The same arguments work when running [from source](building.md#build-and-test).

## Conversion options

The main command is `mediana -i input output`. Input content determines its
format; the output extension selects WAVE PCM16 (`.wav` or `.wave`), MP3 (`.mp3`), PNG (`.png`), WebP (`.webp`) or
MPEG-TS (`.ts`, stream copy by default). WAVE conversion preserves sample rate and channel
order and performs no resampling or dithering. RIFF output must fit its 32-bit
size fields; RF64 is not supported. Named multichannel audio must follow WAVE
speaker order. Still-image output is one image, a video frame at or after `--time-ms`
(default 0), an animation rendered at that time, or a document `--page` (default 1). Vector and animation
images use intrinsic dimensions; PDF and DOCX pages render at up to 96 DPI. See [format coverage](formats/README.md) for supported profiles and limits. WebP defaults to lossless;
`--image-compression Lossy --quality 80` selects lossy color with exact alpha.
`--animate` writes a WebP sequence from TGS or video using shared frame timing.
See [WebP encoding](webp.md). Unsupported output formats
fail explicitly.

## Logging and exit codes

Every invocation first prints the product version and copyright in stderr.
Commands have typed options and generated help. Use `mediana --help` to list
commands and, for example, `mediana audio decode --help` for that command's options.
Add `--log-level Debug` after the command to include diagnostic details, or
`--log-level None` to disable diagnostics. Logs go to stderr; command results go
to stdout. Colors are automatic in an interactive terminal; `--no-color` or the
`NO_COLOR` environment variable disables them.
WAVE, AAC and H.264 conversion, WebP animation and `hls encode` report processed media time,
speed relative to playback and output size immediately, at one-second intervals,
and on completion. HLS counts input video duration once across all variants and
reports their combined transport size. When
`EncodedStreamInfo.CodedDuration` is known, a shared media-time estimator adds
`eta=hh:mm:ss` after a short warmup using smoothed recent processing speed.
The total comes from container metadata, including codec delay and padding; it
does not apply presentation edits. MP3 Xing/Info, WAVE, AIFF and FLAC with a known
sample count provide this metadata. Unknown totals, insufficient progress, stalls
and completion omit the ETA field. No extra file scan or bitrate estimate is used.
If an input frame has no known duration or its time base changes, subsequent
reports show output size without inventing processed time, speed or ETA.

Ctrl+C cancels processing, removes incomplete output and preserves existing destinations. Exit codes are 0 for success, 1 for an unexpected failure,
2 for invalid arguments, 3 for an unsupported operation or format feature,
4 for invalid media data, 5 for file access errors, and 130 for cancellation.

Reusable client operations are described in [Media operations](media-operations.md).

## PDF previews

```sh
./mediana pdf render report.pdf page.png --page 1 --width 1200
./mediana pdf image report.pdf image.png --page 1 --index 0
```

Pages start at one; decoded image indices start at zero. Output files must be new.
Page previews use 96 DPI, reduce proportionally to the requested maximum width and
apply a white background. Image extraction returns RGBA pixels, including masks,
without the image's placement on the page. The supported PDF subset, limits,
font behavior and known rendering gaps are described in [PDF support](pdf.md).

## Updating

Run `mediana update --check` to check for a newer version. See [self-update](updating.md) for supported platforms and verification.
