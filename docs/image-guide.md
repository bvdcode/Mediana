# Images, animation and APK icons

[Documentation](README.md)

Use a format module directly or register an image decoder with the media engine. See [raster codecs](raster-decoding.md), [ICC color conversion](icc-color.md) and [HDR previews](hdr-previews.md).

- [CLI examples](#cli-examples)
- [Library image decoding](#library-image-decoding)
- [APK launcher icons](#apk-launcher-icons)

## CLI examples

```sh
dotnet run --project tools/Mediana.Cli -c Release -- image heic photo.heic preview.png --aspect-width 1 --aspect-height 1
dotnet run --project tools/Mediana.Cli -c Release -- image jp2 scan.jp2 preview.png --aspect-width 1 --aspect-height 1
dotnet run --project tools/Mediana.Cli -c Release -- image jbig2 scan.jb2 preview.png --aspect-width 1 --aspect-height 1
dotnet run --project tools/Mediana.Cli -c Release -- image svg artwork.svg preview.png --width 512
dotnet run --project tools/Mediana.Cli -c Release -- image tgs animation.tgs preview.png --time 0.5 --width 512
```

Raster examples select the primary HEIC item or first JBIG2 page. The final two
arguments explicitly declare pixel aspect ratio; `1 1` means square pixels.
The APIs also expose item selection, all JBIG2 pages and native JPEG 2000 samples.
SVG/TGS width preserves the viewport proportions; TGS time is seconds from its
in-point. Existing output files use the shared confirmation and `--overwrite`
policy. Input, output and workspace have separate budgets; the output allocator is not a whole-process
memory limit.

Supported subsets and limits: [HEIC](heif.md),
[JPEG 2000](jpeg2000.md), [JBIG2](jbig2.md),
[SVG](svg.md), [TGS/Lottie](tgs.md), [PNG](png.md), [JPEG](jpeg.md).
TGS/Lottie expression code is not executed. CLI previews use stored property
values and omit Puppet deformation, with warnings; library callers enable these
policies explicitly through `TgsReaderOptions`.

## Library image decoding

`MediaEngine.DecodeImageAsync(source, allocator, request)` decodes one complete
registered image or document page into the same owned `VideoFrame` used by video
processing. Register `HeicImageDecoder`, `Jpeg2000ImageDecoder`,
`Jbig2ImageDecoder`, `SvgImageDecoder`, `TgsImageDecoder` and `PdfImageDecoder`
explicitly as needed; no format modules are loaded by discovery.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddImageDecoder(new Jpeg2000ImageDecoder(SampleAspectRatio.Square))
    .AddImageDecoder(new HeicImageDecoder(SampleAspectRatio.Square))
    .AddImageDecoder(new Jbig2ImageDecoder(SampleAspectRatio.Square))
    .AddImageDecoder(new SvgImageDecoder())
    .AddImageDecoder(new TgsImageDecoder())
    .AddImageDecoder(new PdfImageDecoder())
    .Build();
MediaBufferAllocator allocator = new(64 * 1024 * 1024);
await using RandomAccessStreamByteSource source = new(File.OpenRead("input.jp2"));
using VideoFrame frame = await engine.DecodeImageAsync(source, allocator);
```

Raster decoder registration requires an explicit pixel-aspect interpretation.
HEIF primary-image transforms are already applied; ICC conversion remains
unsupported. JP2 uses its supported container color space; raw J2K requires a
known source color space supplied to the decoder. Native component APIs retain
their higher precision. The generic result does not infer unknown color metadata
or convert every input to sRGB. Existing processing operations consume this frame.

`ImageDecodeRequest.PageIndex` is zero-based; JBIG2 selects by document page order,
not the page association identifier. Nonzero page/time selection is rejected when
the decoder does not declare that capability. Recognized malformed input fails in
the selected decoder; ambiguous recognition is rejected without trying another
implementation. `ImageProbeLength` and `RecognizeImage(prefix)` expose the same
registry for bounded routing; recognition does not validate the complete input.
The CLI uses these registrations for PNG and WebP image output, including
renamed files. A recognized image failure propagates from that decoder.

SVG XML bytes retain their BOM and encoding declaration; external entities and
implicit external resources remain disabled. TGS/Lottie uses elapsed time from
its in-point, returns the requested timestamp and the selected fractional-frame
duration at TimeSpan resolution. PDF uses zero-based `PageIndex`, defaults to
96 DPI and keeps its page transforms and rendering limits. CLI `--page` remains
one-based and `--time-ms` selects animation time. A container stream selector is
not applicable to images or pages. Format-specific scene/document APIs remain
available for callers that need them.

The caller owns the source and returned frame. Random access starts at source
origin while preserving its sequential cursor; sequential probing is replayed and
consumes input even on failure. `ImageOpenOptions` bounds encoded bytes and probe
size. The supplied allocator counts probe, encoded input, growth buffers and frame
leases. Unknown-length inputs start with up to 8 KiB of encoded capacity and grow
within the byte limit; capacity slack stays counted. Codec workspace and owned
document/component arrays have their module-specific limits. The decoded frame
retains no source or input-buffer lease and survives source disposal. Shared
registries and allocators support independent concurrent requests.

The registered raster path matches independent references for 42 HEIC, 98 JBIG2
and 24 JP2 inputs, including transformed/alpha HEIC, 16-bit component conversion
and a two-page JBIG2 selection check. These checks run in managed .NET and Linux
Native AOT. The registered vector/document path also checks 352 SVG filter
references, 33 supported TGS frames and independent PDF render references, plus
second-page selection. These checks cover the supported decoder subsets and
retain the existing reference tolerances; unsupported features still fail.

## APK launcher icons

Install `Mediana.Images.Apk` and pass the APK stream to the icon reader.

```csharp
using Mediana.Core.Video;
using Mediana.Images.Apk;

await using FileStream apk = File.OpenRead("app.apk");
using VideoFrame? icon = await ApkIconReader.ReadAsync(apk, 128);
```

The reader resolves `android:icon` from the compiled manifest and returns an owned
square RGBA32 frame. It leaves the stream open. When the application omits
`android:icon`, the result is `null`.

The reader supports PNG, WebP, JPEG and adaptive icons with color, bitmap or
solid-painted vector layers. It renders the central adaptive viewport without a
launcher mask. Gradients and vector tint are unsupported. The requested side is
1–4096 pixels. Non-seekable input is buffered up to 256 MiB.
