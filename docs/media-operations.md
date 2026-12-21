# Media operations

The `Mediana` facade exposes reusable operations without console, logging or file-path
requirements. Applications register their modules with `MediaEngineBuilder` and supply
byte sources, destination streams, allocation budgets and cancellation tokens.

`OpenVisualAsync` recognizes an image, document page, animation or container video from
content. A `VisualSession` returns independently owned frames through `ReadFrameAsync`.
The session borrows the source and allocator. Random-access sources retain their sequential
cursor. Each frame must be disposed, including after session disposal. Session calls must
not overlap; failed reads require disposal. Image/probe storage uses the supplied allocator;
container video decoding uses the budget in `VisualOpenOptions.Media`.

`VisualOpenOptions.Request` selects the zero-based document page or elapsed media time.
`StreamIndex` selects container video and is rejected for images/documents. Video rejects
nonzero document page selection. A nonzero video time uses indexed seeking when available
and otherwise decodes sequentially. Both paths return the first frame at or after the target.
For video tracks with a declared presentation origin, requests are elapsed from that origin
and returned frame timestamps retain the source timeline.
`ReadImageSequence` selects animation enumeration instead of a single image.

`ExportPreviewAsync` applies display orientation, sample aspect ratio and sRGB conversion,
then calls the supplied `IImageEncoder`. `ExportAnimationAsync` does the same for an
`IImageSequenceEncoder`, including cumulative duration quantization. These paths use registered
interfaces and do not contain dispatch rules for individual media formats. Animated output
streams through the encoder. Encoded image/animation input remains retained during sequence
decoding; encoded container video is read through its container reader.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
    .AddVideoDecoder(new H264DecoderFactory())
    .AddImageDecoder(new PngImageDecoder())
    .AddImageDecoder(new PdfImageDecoder())
    .Build();

await using RandomAccessStreamByteSource source = new(File.OpenRead("input"));
await using FileStream output = File.Create("preview.png");
MediaBufferAllocator allocator = new(64 * 1024 * 1024);
VisualExportResult result = await engine.ExportPreviewAsync(source, output,
    new PngImageEncoder(), allocator, new()
    {
        MaximumWidth = 640,
        MaximumHeight = 480,
        WarningHandler = message => Console.Error.WriteLine(message)
    }, cancellationToken);
```

The example uses `Mediana`, `Mediana.Codecs.H264`, `Mediana.Codecs.Png`,
`Mediana.Containers.Mp4`, `Mediana.Documents.Pdf`, `Mediana.Core.Memory` and `Mediana.IO`.

Preview export resolves missing SDR labels, assumes square pixels when SAR is absent,
and maps PQ/HLG to sRGB using Hable tone mapping. Set
`VisualExportOptions.ValidationMode` to `MediaValidationMode.Strict` to disable these
defaults. `WarningHandler` receives interpretation diagnostics and image/document
recovery diagnostics. Animation export reports repeated warnings once per operation.
Unsupported features, corrupt data, cancellation, allocation failure and destination
write errors propagate. No operation retries a failed decoder as another format.

An explicitly selected format can set `ImageOpenOptions.DecoderImplementationId` to a
registered implementation. That decoder validates the input even when recognition would
fail; an invalid PDF therefore remains invalid PDF data. Embedded images keep the full
shared decoder registry. `PdfImageDecoder` additionally accepts `embeddedImageIndex` to
extract a decoded image from the selected page through the same image export path.

`TranscodeVideoAsync` uses registered decoder, video encoder and container writer factories.
It accepts optional output dimensions and requires explicit `OmitAudio` for an input that
contains audio. Declared orthogonal rotation and reflection are applied to planar samples;
SAR is inverted when axes swap. `TranscodeAudioAsync`
prepares mono/stereo interleaved Float32 for a registered audio encoder and muxer. Its result
includes priming/padding when the encoder implements `IAudioEncoderTiming`. `RemuxAsync`
copies selected compressed streams and lets the registered writer validate compatibility.

For combined audio and video processing, set `AudioEncodingRequest.GapFill` to
`new AudioGapFillOptions(decodedAudioFormat)` and select a finite interval.
The declared format allows an interval with no decoded frames to produce silence
on the selected sample clock. Decoded block starts map to the nearest sample on
that clock. Existing samples are selected within container edits
and the optional `SourcePresentation`. Read and decode failures propagate.

`VideoPreparation` in `Mediana.Processing` shares native-YUV preparation between file
encoding, complete HLS rendition packages and independently requested AVC HLS windows.

[Two-plane camera frames](video-guide.md#camera-buffers-and-display-output)
are unpacked at their original precision. For RGB input, set
`VideoPreparationOptions.RgbConversion`. Supported formats include RGB24,
BGR24, RGBA32, BGRA32, ARGB32, ABGR32, RGBX32, BGRX32, XRGB32, XBGR32
and planar integer GBR. X bytes are ignored.
`RgbaToYuv420.Apply` returns an owned frame. `Write` accepts a separate
caller buffer for tightly packed Y, Cb and Cr planes. Both preserve the
source primaries and transfer function and convert stored RGB samples to the selected matrix
and range. Chroma cells are averaged before rounding, including odd image edges.
Set `VideoPreparationOptions.BackgroundColor` to composite straight RGB or YUV
alpha before resizing. It accepts full-range RGB bytes in the source primaries
and transfer function. The low-level default requires opaque input. For
subsampled YUV, chroma coverage is averaged over the visible pixels in each cell.

Integer monochrome input such as 16-bit FFVHUFF supplies luma directly.
Preparation fills both chroma planes with neutral samples. The automatic
SDR policy assumes full range for unlabelled monochrome input.

`VideoPreparationOptions` selects storage bounds and an optional output pixel format.
By default, monochrome and YUV inputs retain their decoded precision.
Selecting `VideoPixelFormat.Yuv420P8` explicitly permits rounded,
saturating reduction of higher-precision samples. This operation preserves transfer functions and
color primaries and performs no HDR tone mapping. Dimension changes use the exact area
filter and preserve display aspect through SAR. Oriented chroma is bilinearly resited to
center using its declared source location. Unknown chroma siting is rejected when orientation
needs it. Identity operations share the input pixels; transformations allocate planar output
directly without an RGB intermediate. Current area scaling requires even-sized eight-bit 4:2:0.

`AvcHlsTranscodeSession.Create` accepts the same `VideoPreparationOptions` after encoder
options. Configuration and initialization do not read source media payloads. Each segment
request creates fresh preparation/codec state, seeks to decoder preroll and processes only
the selected frame-aligned interval. `HlsRenditionOptions.FramePreparation` applies one shared
stage before frames fan out to the rendition-specific resizers.

`ExportPcmAsync` accepts an `IAudioFrameWriterFactory`, such as `WavePcmWriterFactory` from
`Mediana.Containers.Wave`. It converts sample representation without changing sample rate
or channel layout. The facade depends on the frame-writer contract, and container modules
remain independent of processing implementations. `MonoAudioReader` in
`Mediana.Processing.Audio` shares explicit mono mixing, resampling and sample conversion
between waveform analysis and PCM export. `PcmStreamWriter.WriteFramesAsync` from
`Mediana.IO` writes a stable interleaved format with explicit byte order.

Operations borrow their destinations. Only successful completion finalizes container output;
partial output must be discarded on failure. File replacement, temporary files and overwrite
confirmation belong to the application. `MediaOutputProgress` reports processed duration,
written bytes and completion; declared total duration is optional. Written bytes count
successful writes, including header rewrites. Applications decide how to render progress,
estimates and diagnostics.
