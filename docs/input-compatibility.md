# Input compatibility and diagnostics

The default `MediaValidationMode.Compatible` lets readers apply their documented
recoveries. No logger is required. To collect diagnostics, pass a warning
handler to the modules and operations used by the application:

```csharp
Action<string> warn = Console.Error.WriteLine;
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new Mp4ReaderFactory(new() { WarningHandler = warn }))
    .AddStreamMetadataReader(new H264StreamMetadataReader(new() { WarningHandler = warn }))
    .AddVideoDecoder(new H264DecoderFactory(null, warn))
    .AddAudioDecoder(new AacDecoderFactory(MediaValidationMode.Compatible, warn))
    .Build();
VisualExportOptions preview = new() { WarningHandler = warn };
```

Use `MediaValidationMode.Strict` in the relevant reader, decoder or processing
options to reject inputs that require those recoveries. Each registration owns
its own policy. A service can inspect headers strictly and use compatible
decoding for previews on the same engine.

| Input or operation | Compatible behavior |
| --- | --- |
| H.264 | Reads zero padding after SPS trailing bits. After decoding every macroblock and the closing CABAC bin, ignores extra tail bytes that do not form complete zero words. Uses the signaled buffering and reorder counts when the level understates the required buffer. When counts are absent, the decoder infers bounds. A contradictory picture-timing display hint is discarded in favor of the coded picture structure. Probe preserves the declared level. |
| MPEG-4 elementary stream descriptors | Clips an oversized ES or decoder-config wrapper to its parent or to the start of the following SL configuration at a descriptor boundary. The required decoder configuration must fit in full. If the audio configuration itself cannot be used, general container inspection exposes the track and encoded samples, and video remains available. Opening that audio track for decoding still requires a usable configuration. |
| AAC | Accepts a zero-only suffix beyond byte alignment in AudioSpecificConfig. Explicit SBR and PS signaling is preserved. |
| Preview and video preparation | Preview export resolves missing SDR labels and SAR, tone maps PQ/HLG, and spatially interpolates the leading field where needed. File and HLS video preparation share the color and field policies for encoding. The raw frame retains the source metadata. |
| Matroska, WebM and ProRes | Matroska accepts an all-zero suffix after a known Segment boundary. ProRes handles documented legacy alpha slice endings. |
| JPEG and PDF | JPEG accepts bounded metadata alignment and JFIF variations, short zero padding and a redundant terminal restart marker with the expected number. PDF can ignore bytes after a complete JPEG inside a bounded image stream. |
| Word and TGS | Word accepts fractional measurements. TGS can render stored expression values and omit Puppet deformation, reporting the visual omissions. |

Cancellation, I/O failures, allocation limits and missing data needed to
reconstruct a requested image or audio stream still surface as errors.

For pixel and timestamp behavior see [H.264 decoding](h264-interlaced.md),
[video processing](video-guide.md), [JPEG](jpeg.md) and [TGS](tgs.md).
