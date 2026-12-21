# Automatic file operations

[Library integration](library-guide.md) · [Packages](packages.md)

Install `Mediana.Auto` to use the built-in readers and decoders through `MediaFile`.
The package targets .NET 11. Its catalog is generated when the library is built.
Updating the package brings in new built-in readers and decoders without application registration,
assembly scanning or a generator in the consumer project. The CLI uses the same catalog.

## Register decoders on a custom engine

Use `AddAudioVideoDecoders()` to combine your own container selection with the
audio and video decoders used by HLS and the video decoders used by frame
extraction. Set the media buffer budget separately for each session.

```csharp
using Mediana;
using Mediana.Containers.Mp4;
using Mediana.IO;

MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new Mp4ReaderFactory())
    .AddAudioVideoDecoders(Console.Error.WriteLine)
    .Build();

await using RandomAccessStreamByteSource input = new(File.OpenRead("movie.mp4"));
await using PlaybackSession playback = await engine.OpenPlaybackAsync(input,
    inputOptions: new MediaOpenOptions { BufferBudgetBytes = 128L * 1024 * 1024 });
```

The optional callback receives decoder warnings. Container readers, image
decoders and encoders remain explicit. A duplicate decoder implementation
identifier rejects the entire registration and leaves the builder unchanged.

## Inspect a file and export a frame

```csharp
using Mediana;

await using FileStream input = File.OpenRead("movie.mkv");
const long budget = 128L * 1024 * 1024;
MediaInfo info = await MediaFile.ProbeAsync(input, new MediaOpenOptions { BufferBudgetBytes = budget });
Console.WriteLine(info.PrimaryVideoStream?.CodecId);
Console.WriteLine(info.PrimaryAudioStream?.CodecId);

await using FileStream frame = File.Create("preview.webp");
VisualExportResult preview = await MediaFile.ExtractFrameAsync(input, frame, TimeSpan.FromSeconds(1),
    new() { BufferBudgetBytes = budget, Format = MediaFrameFormat.Webp, MaximumWidth = 640, Quality = 82 });
```

The input signature chooses the reader. `MediaInfo` remains valid after closing the
input. For an image or a document, inspect `info.Image` and `info.Metadata`.
The frame API also accepts a still image, animation time or zero-based document
`PageIndex`. PNG is the default. JPEG and lossy WebP accept a quality setting.
WebP without a quality setting is lossless. Width and height are upper bounds.

Probe, frame extraction and HLS can run independently. Each takes its own
`BufferBudgetBytes` limit. The read cache (512 KiB), inspection and processing
share one media buffer budget per operation. Exceeding it throws
`MediaMemoryLimitException`. The limit excludes caller streams, managed metadata,
runtime overhead and temporary file storage.

The primary tracks are the first video and audio tracks in container order.
Embedded covers and attachments do not supply a video track. Use `info.Streams`
to inspect the other tracks. Set `MediaFrameOptions.StreamIndex` to select a
specific video track. The result reports the source `StreamIndex` and `FirstTimestamp`.
HLS reports the selected input tracks as `VideoStream` and `AudioStream`.

For MP4, the automatic APIs use movie time including an initial empty edit.
`info.Container.StreamInfo[index].PresentationRange` gives the declared visible
interval when available. If the edits cannot be represented on a linear timeline,
inspection preserves native track metadata and reports `PresentationRestriction`.
Frame extraction and HLS planning report unsupported operations separately.
For example, HLS can copy compatible AVC packets even when decoding those
pictures for a preview would require an unsupported codec feature.

## Convert a file

```csharp
await using FileStream movie = File.Create("clip.mp4");
MediaConversionResult result = await MediaFile.ConvertAsync(input, movie,
    new(MediaOutputFormat.Mp4)
    {
        Start = TimeSpan.FromSeconds(3),
        Duration = TimeSpan.FromSeconds(10),
        MaximumHeight = 720,
        AudioBitRate = 128000,
        WarningHandler = Console.Error.WriteLine
    });
```

Choose zero-based `VideoStreamIndex` or `AudioStreamIndex` to override the
primary tracks for conversion or HLS.
Use `IncludeAudio = false` for silent video. The output formats are MP4,
MPEG-TS, audio-only M4A, MP3 and signed PCM16 WAVE. WAVE preserves the
sample rate and channel layout. `CopiedVideo` and `CopiedAudio` are true for
packet copy, false for decoding and encoding, and null for absent tracks.

`MaximumWidth` and `MaximumHeight` constrain both the oriented sample grid
and the image displayed with square pixels when the pixel aspect ratio is known.
For example, a 94 × 62 track with 4:3 pixels rotated 90° displays at 62 × 125.
A height limit of 110 requires encoding. A width limit of 64 permits copying.

Copy requires compatible packet framing, timing and independently decodable
video boundaries. An exact cut can require encoding only one of the tracks.
Setting `VideoQuantizer` (H.264 QP), `VideoBitRate` or `AudioBitRate` explicitly
requests encoding on the corresponding track. Conversions use H.264 and AAC
for movie output and Layer III for MP3. Existing compatible tracks can retain
their original codecs. The library writes to the supplied destination and
does not return an in-memory copy of the file.

## Serve a VOD rendition

```csharp
await using MediaHlsSession hls = await MediaFile.OpenHlsAsync(input, new()
{
    BrowserCompatible = true,
    BackgroundColor = new(255, 255, 255),
    SegmentDuration = TimeSpan.FromSeconds(6),
    MaximumSegmentBytes = 64L * 1024 * 1024,
    BufferBudgetBytes = 512L * 1024 * 1024
});
string master = await hls.CreateMasterPlaylistAsync("video.m3u8");
string playlist = hls.CreateMediaPlaylist(n => $"segments/{n}.ts");
int number = hls.SegmentCount - 1;
await using FileStream segment = File.Create($"{number}.ts");
await hls.WriteSegmentAsync(number, segment);
```

H.264 output is opaque. The example composites transparent video over white.
`BackgroundColor` defaults to black and takes three RGB bytes in the source
color space. Set it to `null` to reject transparency. PNG frame extraction
preserves the source alpha independently of the HLS background.

The optional browser profile targets progressive 8-bit H.264 4:2:0
(Baseline, Main or High through level 4.1), up to 1920 × 1080 or its portrait
equivalent. Encoding accounts for picture rate and preserves display aspect.
Compatible AAC-LC mono and stereo pass through. Surround audio is mixed to
stereo, other supported audio is converted to AAC-LC, and silent video stays
silent. Use `RequireAac` alone to constrain the audio codec without applying
the browser video profile.

`hls.Plan` exposes track decisions, bandwidth estimates and segment size checks.
The target duration is advisory. Matroska can use sparse video cues with
`MaximumSegmentDuration` and `MaximumSegmentBytes`. Opening inspects the first
and potentially oversized or unknown intervals within a four-window budget
when a byte limit is set. Other intervals are checked on demand. Estimates
are provisional. The writer enforces the byte limit on every transport packet.
An unsuitable cue index can require a packet index and video encoding.

Serialize calls on each session. Adjacent video intervals reuse the decoder.
Seeking restarts at an appropriate access point. If the master playlist needs
a sample to calculate bandwidth, the session retains that first segment for
replay. `CachedSegmentBytes` reports its payload. `AllocatedBufferBytes` reports
live charges against `BufferBudgetBytes`, including rented capacity, the read
cache and retained media buffers. The default budget is unlimited. Managed
metadata, runtime overhead and caller-owned streams are outside this accounting.

### Reopen the same file between requests

For seekable input, detach before closing the caller's stream. Attach a new
readable, seekable stream at the same file origin before the next read.

```csharp
await hls.DetachInputAsync();
await input.DisposeAsync();
await using FileStream replacement = File.OpenRead(path);
hls.AttachInput(replacement);
try
{
    await hls.WriteSegmentAsync(1, destination, cancellationToken);
}
finally
{
    await hls.DetachInputAsync();
}
```

The session checks the remaining length. The caller must guarantee identical
bytes, for example by pinning a storage object version. A changed file needs
a new session. Forward-only inputs already use session-owned temporary storage.

## Classify read failures

Use `MediaReadErrors.Classify(error)` from `Mediana.IO` in exception filters for
metadata, frame extraction, preview export and HLS, including segment writes.

| `MediaReadErrorKind` | Meaning |
| --- | --- |
| `InvalidData` | A recognized structure is malformed or ends before its required bytes. Container readers throw `InvalidDataException`. XML and JSON syntax errors also belong to this category. |
| `Unsupported` | The signature is unknown or too short to identify, or the requested operation, codec or feature is unavailable. |
| `Source` | The input stream failed during a read or seek. The original exception is preserved, including `EndOfStreamException`, `InvalidDataException` and `NotSupportedException`. |
| `Other` | Cancellation, a buffer budget limit or another failure outside these categories. |

Pass the exception caught from the operation directly to the classifier.
The stream adapters record the origin of a failure without changing the exception.
Cancellation keeps its normal `OperationCanceledException` semantics.
An ordinary zero-byte read signals EOF. An exception thrown by the stream
signals a source failure even at the same byte offset.

Only the data needed by the operation is checked. A readable header can supply
metadata even if a later frame is incomplete. HLS may first read a damaged
packet when the segment is requested. Check each operation independently.

## Streams and costs

- Use distinct readable and writable streams. All caller streams remain open.
  The current input position is the start of the file. The position of a
  seekable input is preserved. Do not access it concurrently.
- A forward-only input is consumed to EOF into a temporary file. This is a
  file API for finite inputs. A non-seekable destination for MP3 or WAVE
  also requires temporary storage for header finalization. MP4 uses disk
  space for encoded payload while the faststart index is prepared.
- HLS and mixed or encoded video conversion require an indexed reader.
  Sequential readers support compatible full stream copy and audio conversion.
  Individual readers and encoders retain their format restrictions.
- Pass a cancellation token to asynchronous operations. Discard unfinished
  output on cancellation or failure. Use the [modular API](library-guide.md)
  to supply custom codecs, enforce allocation budgets or control validation.
