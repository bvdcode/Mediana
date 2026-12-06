# Raster decoding and metadata

All raster decoders implement `IImageDecoder` and `IImageInfoReader`. Recognition
uses signatures or, for signatureless TGA, a validated structural header.
The CLI and `ImageResources.DefaultDecoders` register the
same decoder implementations; images embedded in SVG and documents use the
supplied `ImageDecodeContext`.

JPEG, PNG, GIF, BMP, WebP, TIFF and HEIC (square pixel aspect) are available
through the default registry. Supply encoded bytes from any file name.

```csharp
using VideoFrame image = await ImageResources.DefaultDecoders.DecodeAsync(
    encoded, new ImageDecodeRequest(), allocator, cancellationToken);
```

For a camera RAW stream, `Mediana.Images.Metadata` exposes the original embedded
JPEG and can decode it directly in display orientation.

```csharp
RawImagePreview? preview = await RawPreviewReader.ExtractAsync(
    source, requestedSize: 800, cancellationToken: cancellationToken);
if (preview is not null)
{
    using VideoFrame image = preview.DecodeForPreview(allocator, cancellationToken);
}
```

The requested size is the long edge in pixels. Selection minimizes area among
sufficient images and otherwise chooses the largest area. Equal areas retain
directory order. The reader consumes the stream from its current position, leaves
it open, and retains only the selected JPEG in the result. For seekable Canon
CR3 streams it reads the movie index, embedded JPEG headers and the selected
JPEG payload. Camera sample data and unselected JPEG scans are skipped. Other
RAW readers and sequential streams buffer the encoded input.
`maximumInputBytes` bounds the input. A recognized RAW with no declared preview
returns null. Invalid preview extents and malformed directories raise read errors.
Pixel decoding validates compressed samples. JPEG orientation takes precedence
over the preview directory and camera orientation, including an explicit value of 1.

`DecodeForPreview` carries the extraction size into the JPEG decoder. To supply
other decode options, pass an `ImageDecodeRequest` with `PreferredLongEdge` to
`Decode`.
JPEG selects a native DCT reduction (1, 2, 4 or 8) that retains the requested
dimensions. The 1/8 mode uses only the mean of each 8 × 8 block and is selected
when at least two block samples fit per target pixel on each constrained axis.
For example, a 6000 × 4000 JPEG requested at 2560
decodes to 3000 × 2000 before the final resize. Intermediate dimensions round up
to whole samples. For exact output geometry, size the final resize using the
original display dimensions. Omit the hint for full-resolution
pixels and use `preview.Encoded` for the original JPEG. The same hints work with
standalone JPEG and PNG. Each specified axis constrains reduction. `MaximumPixels`
always applies to the source dimensions. JPEG progressive scans still need
full-resolution coefficient storage. Reduced JPEG reconstruction averages encoded
component samples before color conversion, so its pixels can differ from a
full decode followed by linear-light resizing, especially on thin, high-contrast lines.

| Module | Decoded representations |
| --- | --- |
| `Mediana.Codecs.Qoi` | [QOI RGB/RGBA](qoi.md), complete opcodes and transfer declarations |
| `Mediana.Codecs.Pnm` | [PBM/PGM/PPM](pnm.md), plain/binary, 16-bit samples and binary page sequences |
| `Mediana.Codecs.Tga` | [TGA](tga.md), raw/RLE, palette, gray/alpha and RGB/alpha |
| `Mediana.Codecs.Bmp` | BMP palettes at 1/4/8 bits, RGB16/24/32, contiguous bitfields, RLE4/RLE8, top-down rows, OS/2 core and Windows V2–V5 headers; ICO/CUR PNG and DIB entries, alpha and AND masks; [ANI sequences](ani.md) with step/time selection |
| `Mediana.Codecs.Gif` | GIF87a/89a, global/local palettes, GIF LZW, four-pass interlace, transparent indices, disposal 0–3, frame delays and loop metadata |
| `Mediana.Codecs.Tiff` | Classic TIFF and BigTIFF, both byte orders, strips/tiles, chunky/separate unsigned 1/2/4/8/16-bit samples, gray/RGB/palette/CMYK, straight/associated alpha and orientations 1–8 |
| `Mediana.Codecs.Webp` | VP8 keyframes and VP8L, raw/compressed filtered alpha, extended RIFF, animation rectangles, source-over/replacement, disposal, timing, loop/background metadata |

TIFF compression includes uncompressed samples, PackBits, TIFF LZW, zlib/Deflate,
CCITT modified Huffman, Group 3/4 and JPEG compression 7 with shared JPEG tables.
JPEG gray, RGB, YCbCr and CMYK blocks use the TIFF photometric declaration and
orientation; embedded JPEG presentation metadata does not override the enclosing
TIFF. Upright full-width strips write directly into the final output allocation. Non-JPEG subsampled
YCbCr, legacy JPEG compression 6, signed/floating-point samples and CCITT
uncompressed extensions remain open. GIF plain-text rendering remains open.
The pixel output of these decoders is straight RGBA8. Sixteen-bit TIFF samples
are rounded to eight bits after associated-alpha normalization.

## Selection and ownership

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddImageDecoder(new BmpImageDecoder())
    .AddImageDecoder(new IcoImageDecoder())
    .AddImageDecoder(new GifImageDecoder())
    .AddImageDecoder(new TiffImageDecoder())
    .AddImageDecoder(new WebpImageDecoder())
    .Build();

using VideoFrame page = await engine.DecodeImageAsync(encoded, allocator,
    new ImageDecodeRequest { PageIndex = 1 }, cancellationToken: cancellationToken);
```

`PageIndex` is zero-based and selects TIFF pages or ICO/CUR directory entries.
GIF and WebP implement `IImageSequenceDecoder`: enumeration produces one cycle
with the declared delays, including zero delays. `Time` selects a frame after
compositing all preceding frames. Each returned frame owns its pixels and remains
valid when enumeration advances or the decoder is disposed. Callers dispose each
frame; early enumeration termination releases canvas/workspace storage.

Encoded memory is borrowed through the call or enumeration. The allocator
accounts for output storage, animation canvases/backups and decoded blocks.
TIFF expands one strip/tile at a time. A still WebP/GIF transfers its final canvas
without a second complete RGBA copy. Objects, input storage and BCL compression
internals are outside the live-buffer budget. Cancellation is checked during
parsing, image rows, compression and canvas operations. `MaximumPixels` is an
optional caller policy; these decoders impose no default megapixel cap.

## Metadata without sample decoding

`WebpInfoReader.ReadInfoAsync` and `WebpImageDecoder.ReadInfoAsync` return canvas
geometry, codec/frame data, animation rectangles/timing and original ICC/XMP
bytes. EXIF/GPS is parsed by `ExifMetadataReader`. Image samples need not be
valid for metadata inspection to succeed. ICC profiles remain attached to the
frame. Common [ICC conversion](icc-color.md) supports RGB/gray matrix/TRC
profiles and CMYK AToB LUT transforms. Profiled CMYK JPEG preserves four-channel
ink samples until conversion; RGB/gray LUT transforms remain open.

`TiffMetadataReader.Read` inspects TIFF and these initial TIFF-based RAW families:

- Adobe DNG, identified by `DNGVersion`.
- Canon CR2, identified by its CR2 header and sensor directory pointer.
- Nikon NEF and Sony ARW, identified by camera make and CFA sensor directories.

The selected RAW directory supplies sensor dimensions instead of the thumbnail.
The metadata tree preserves all recognized directory fields, SubIFDs, EXIF/GPS,
CFA layout, compression, crop/active-area fields, DNG calibration values and
opaque MakerNotes. DNG's declared `0/0` unknown rational values remain `0/0`.
Vendor MakerNote interpretation, RAW sample decoding/demosaicing and other RAW
container families (CR3, RAF, ORF and RW2) are separate capabilities.

```text
mediana probe picture.webp
mediana -i camera.dng
mediana -i picture.bmp preview.png
mediana -i icon.ico preview.png --page 2
mediana -i scan.tif preview.png --page 2
mediana -i animation.gif frame.png --time-ms 120
mediana -i animation.webp output.webp --animate
```

### Specialized image previews

- **INSP** displays the leading JPEG from an Insta360 photograph with a recognized
  camera trailer. The preview uses the stored projection. The decoder shares
  the existing JPEG registration and retains the JPEG metadata.
- **PSD and PSB** display the largest embedded JPEG or raw RGB thumbnail using
  its stored dimensions. Photoshop 4 BGR thumbnails are converted to RGB.
  [PSD/PSB inspection](image-inspection.md#psd-and-psb) reports the actual canvas
  and can supply the original JPEG thumbnail bytes.
- **DICOM** displays frame zero of a Part 10 image with native implicit or explicit
  VR little-endian encoding and 8-bit or 16-bit monochrome pixel storage. It
  uses stored modality rescale, display window, sample polarity and pixel
  aspect information for the supported cases.
- **XCF** composes ordinary saved raster layers with normal blending, transparency,
  opacity and layer masks. It supports 8-bit RGB, grayscale and indexed samples
  with raw, RLE or zlib-compressed tiles.

```text
mediana -i photo.insp preview.png
mediana -i project.psd preview.png
mediana -i scan.dcm preview.png
mediana -i artwork.xcf preview.png
```

[PCX inspection](image-inspection.md#pcx) is available independently of raster decoding.

The public Insta360 X6 example matches the leading JPEG pixel-for-pixel.
Three public CT and MR images match pydicom after windowing. The three
layered XCF fixtures match GIMP 2.10.36 exports in every RGBA channel.
The Linux Native AOT CLI exercises all four preview paths. TIFF recognition
checks the first directory against the known input length, including when a
DICOM preamble retains a TIFF marker.

## Verification

The procedural corpus covers 100 BMP/ICO, TIFF and WebP cases, plus GIF frame
references. Independent pixels come from Pillow/libtiff, FFmpeg and libwebp;
TIFF 16-bit associated-alpha fixtures also verify sample normalization before
quantization. Lossless output matches every RGBA byte. GIF comparisons disregard
RGB hidden by zero alpha. JPEG and VP8 comparisons allow up to four levels of
RGB difference for inverse transform/color-conversion rounding; alpha is exact.

Managed tests check page/time selection, retained frames, metadata-only inputs,
400 truncated/mutated streams, cancellation, early stop and allocator release.
The raster corpus also runs in Native AOT. Standard EXIF/GPS and JBIG2 tests pass
after sharing TIFF directory parsing and CCITT tables. CLI tests verify signature
recognition under an unrelated extension, probing, PNG conversion and RAW metadata.
Broad CPU and whole-process peak-memory comparisons remain open.

Specifications: [GIF89a](https://www.w3.org/Graphics/GIF/spec-gif89a.txt),
[TIFF 6.0](https://www.itu.int/itudoc/itu-t/com16/tiff-fx/docs/tiff6.pdf),
[BigTIFF](https://libtiff.gitlab.io/libtiff/specification/bigtiff.html),
[Windows bitmap structures](https://learn.microsoft.com/en-us/windows/win32/gdi/bitmap-structures),
[WebP RIFF](https://developers.google.com/speed/webp/docs/riff_container),
[VP8L](https://developers.google.com/speed/webp/docs/webp_lossless_bitstream_specification),
[VP8](https://www.rfc-editor.org/rfc/rfc6386),
[DNG 1.6](https://helpx.adobe.com/content/dam/help/en/photoshop/pdf/dng_spec_1_6_0_0.pdf).

OpenEXR scanline HALF/FLOAT, multipart selection, HDR sample preservation and exact supported compression variants are described in [OpenEXR decoding](openexr.md).
