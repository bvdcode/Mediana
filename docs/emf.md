# EMF images

`EmfImageDecoder` in `Mediana.Codecs.Bmp` renders the full-canvas bitmap form
of EMF. It accepts an EMF header followed by one `EMR_STRETCHDIBITS` record
and `EMR_EOF`. The drawing copies the full uncompressed 24- or 32-bit DIB to
the full canvas at the stored size using `SRCCOPY` and `DIB_RGB_COLORS`.
Input is borrowed, and the returned RGBA buffer counts against the caller's
allocation budget. The CLI and embedded-image defaults recognize the signature.

Two embedded bitmaps from a Word document matched independently reconstructed
1232×1744 RGB images pixel for pixel. Tests exercise bottom-up storage, unused
32-bit DIB alpha bytes and invalid record extents. EMF vector drawing, EMF+,
other raster operations and in-record scaling are outside this coverage.

[Microsoft EMF specification](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-emf/)
