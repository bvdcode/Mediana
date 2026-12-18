# Automatic file operations

[Library integration](library-guide.md) · [Packages](packages.md)

Install `Mediana.Auto` to use the built-in readers and decoders through `MediaFile`.
The package targets .NET 11. Its catalog is generated when the library is built.
Updating the package brings in new built-in readers without application registration,
assembly scanning or a generator in the consumer project. The CLI uses the same catalog.

## Inspect a file and export a frame

```csharp
using Mediana;

await using FileStream input = File.OpenRead("movie.mkv");
MediaInfo info = await MediaFile.ProbeAsync(input);
foreach (var stream in info.Streams)
{
    Console.WriteLine($"{stream.StreamIndex} {stream.Kind} {stream.CodecId}");
}

await using FileStream frame = File.Create("preview.webp");
await MediaFile.ExtractFrameAsync(input, frame, TimeSpan.FromSeconds(1),
    new() { Format = MediaFrameFormat.Webp, MaximumWidth = 640, Quality = 82 });
```

The input signature chooses the reader. `MediaInfo` remains valid after closing the
input. For an image or a document, inspect `info.Image` and `info.Metadata`.
The frame API also accepts a still image, animation time or zero-based document
`PageIndex`. PNG is the default. JPEG and lossy WebP accept a quality setting.
WebP without a quality setting is lossless. Width and height are upper bounds.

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

Each operation selects the first track of each requested kind in container order.
Choose zero-based `VideoStreamIndex` or `AudioStreamIndex` to override this.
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
await using MediaHlsSession hls = await MediaFile.OpenHlsAsync(input,
    new() { SegmentDuration = TimeSpan.FromSeconds(6), RequireAac = true });
string master = await hls.CreateMasterPlaylistAsync("video.m3u8");
string playlist = hls.CreateMediaPlaylist(n => $"segments/{n}.ts");
int number = hls.SegmentCount - 1;
await using FileStream segment = File.Create($"{number}.ts");
await hls.WriteSegmentAsync(number, segment);
```

Keep the input and session open for subsequent requests. Each segment is
addressable independently. Serialize calls on a given session. Separate
sessions need independent input streams. `hls.Plan` exposes track decisions,
bandwidth estimates and segment size checks. Setting `RequireAac` allows
compatible H.264 to be copied while other audio is converted to AAC.

The target duration is advisory. Set `MaximumSegmentDuration` or
`MaximumSegmentBytes` for hard limits. Compatible Matroska input can use
sparse video cues when no resizing, forced video encoding or hard limit
is requested. This defers restart checks until the corresponding window
is opened. Other plans use the packet index. Master playlist generation
can measure a segment if no bandwidth estimate is available.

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
