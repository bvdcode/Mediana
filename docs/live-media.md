# Live camera input

## Motion JPEG over HTTP

Reference `Mediana.Streaming.Http` to read a `multipart/x-mixed-replace` response
as a single MJPEG track. Each packet contains an independent JPEG picture.
For decoded RGBA frames, reference `Mediana` and `Mediana.Codecs.Jpeg` as well.

```csharp
using Mediana;
using Mediana.Codecs.Jpeg;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Streaming.Http;

MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new MjpegDecoderFactory()).Build();
MediaBufferAllocator allocator = new(bufferBudgetBytes);
MjpegHttpOptions options = new()
{
    Client = httpClient,
    StallTimeout = TimeSpan.FromSeconds(10),
    WarningHandler = onWarning
};
await using MjpegHttpReader camera = await MjpegHttpReader.OpenAsync(address, allocator, options, cancellationToken);
await using VideoSession video = engine.OpenVideo(camera, allocator);
while (await video.ReadFrameAsync(cancellationToken) is VideoFrame frame)
{
    using (frame)
    {
        await displayAsync(frame, cancellationToken);
    }
}
```

Use the same allocator for input and decoding. An open video session owns its
reader. The outer disposal also covers failure to open the session. Call
`camera.ReadPacketAsync` directly instead of opening a video session to keep
the JPEG bytes. Dispose each packet after use. Only one read may be pending.

The reader owns the HTTP response. A supplied `HttpClient` stays caller-owned
and can supply credentials and transport settings. For an existing HTTP body
use `MjpegHttpReader.Open(body, contentType, allocator, options)`. Keep that
stream open until the reader is disposed. The stream must support cancellation
of asynchronous reads for timeouts to interrupt stalled input.

- With a part length, the reader returns the picture as soon as the payload
  arrives. Without a length it waits for the next multipart delimiter.
- The first picture starts at zero. Subsequent timestamps follow monotonic
  arrival time at the reader. Set `FrameRate` for a recording with a known
  constant cadence. This also supplies packet durations.
- `StallTimeout` applies separately to connection setup through response headers
  and to each complete picture. The default is infinite. After a timeout,
  interrupted read or malformed stream, dispose the reader before reconnecting.
- `MaxHeaderBytes` and `MaxFrameBytes` can bound the header sections and each
  body. A declared large length alone does not reserve the whole frame.
- Compatible validation reports recovered boundary declarations, bare LF,
  skipped non-JPEG parts and missing terminal delimiters to `WarningHandler`.
  Use `MediaValidationMode.Strict` to reject these deviations. Truncated
  payloads, conflicting lengths and JPEG decoding errors remain errors.
