# Library integration

[Documentation](README.md)

Use [automatic file operations](automatic-files.md) with `Mediana.Auto` or compose an engine from the modules you need. See [packages](packages.md) for module selection and [media operations](media-operations.md) for higher-level entry points.

- [Inspect an MP4 file](#inspect-an-mp4-file)
- [Write a faststart MP4](#write-a-faststart-mp4)
- [Connecting modules](#connecting-modules)
- [Random access sources](#random-access-sources)
- [Buffer ownership](#buffer-ownership)
- [Resource budgets](#resource-budgets)
- [Time, frames and execution](#time-frames-and-execution)

## Inspect an MP4 file

```sh
dotnet add package Mediana
dotnet add package Mediana.Containers.Mp4
```

```csharp
using Mediana;
using Mediana.Containers.Mp4;
using Mediana.IO;

MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new Mp4ReaderFactory())
    .Build();

await using RandomAccessStreamByteSource source = new(File.OpenRead("input.mp4"));
MediaInfo info = await engine.ProbeAsync(source);
Console.WriteLine(info.Streams.Count);
```

The container reader reports stream metadata without a decoder. See
[stream inspection](video-guide.md#inspecting-streams-and-metadata) for codec
metadata readers and sample access.

## Write a faststart MP4

For a whole-file copy, pass a random-access source and a separate writable
destination to `Mp4FastStart.CopyAsync(source, destination, allocator, token)`.
No codec registration is required. The operation preserves the compressed
samples, track descriptions, edits and metadata of a self-contained classic MP4.

For transcoding, register the source reader and decoders, an
`H264EncoderFactory`, an `AacEncoderFactory`, and an `Mp4WriterFactory` on the
engine. Use `MovieTranscodeOptions` to configure video preparation and audio
channel selection. For example, with an indexed Matroska source:

```csharp
MediaProcessingResult result = await engine.TranscodeMovieAsync(
    source, destination, "h264", "aac", "mp4", allocator,
    new MovieTranscodeOptions { OutputPixelFormat = VideoPixelFormat.Yuv420P8 },
    cancellationToken: token);
```

This selects the first video and all available audio tracks. Encoder factories
supply the quality and bitrate settings. The MP4 writer stores AAC on its sample
clock and expresses priming, padding and delayed track starts using edit lists.

## Connecting modules

Choose container readers explicitly. Register individual decoder factories or use
[`AddAudioVideoDecoders()`](automatic-files.md#register-decoders-on-a-custom-engine)
from `Mediana.Auto` to register the built-in audio and video catalog.
Factories declare stable implementation identifiers, and decoder factories also
declare the codec identifier and validate a specific stream configuration.
Factories must have immutable descriptors and support independent session creation.
Decoder factories may implement `IRandomAccessDecoderFactory` to provide restart
inspection; indexed containers implement `IIndexedContainerReader` independently.

Duplicate implementation identifiers are rejected when registering. If two factories
match the same input/configuration, opening fails explicitly. There is no arbitrary
selection based on registration order.

With application-provided `containerFactory` and `decoderFactory`:

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(containerFactory)
    .AddVideoDecoder(decoderFactory)
    .Build();

await using StreamByteSource source = new(File.OpenRead(path));
await using VideoSession session = await engine.OpenVideoAsync(
    source,
    streamIndex: 0,
    options: new MediaOpenOptions { BufferBudgetBytes = 64 * 1024 * 1024 },
    cancellationToken: cancellationToken);

using VideoFrame? frame = await session.ReadFrameAtOrAfterAsync(
    new MediaTimestamp(5, new TimeBase(1, 1)),
    cancellationToken);
```

The example requires namespaces `Mediana`, `Mediana.IO`, `Mediana.Core.Timing`
and `Mediana.Core.Video`. The caller chooses the actual video stream index.
The timestamp is in the stream's presentation timeline, not a normalized movie timeline.

`ReadFrameAtOrAfterAsync` scans **remaining** decoded frames and returns the first
presentation timestamp at or after the target. It does not seek, return the nearest
frame, infer missing timestamps or replace an out-of-range request with an earlier
frame. End of stream returns null. A frame without a timestamp causes a clear error.

`VideoSession.CanSeek` reports whether the container supplies indexed packets and
the decoder supplies restart inspection. `SeekAsync(target)` restarts at a
codec-validated candidate at or before the target, or at the first packet when
the target precedes it. Follow it with `ReadFrameAtOrAfterAsync(target)` to discard
preroll. Seeking can move backward and restart after EOF; retained frames remain
valid. The MP4/MOV and H.264 combination supports this operation. A container
sync flag alone cannot authorize decoder restart. Unsupported seeking fails
explicitly. Cancellation or seek failure makes the session terminal; dispose it.
Packet and frame budgets remain cumulative across seeks.

Opening borrows the caller's source for the session lifetime. Sequential sources
are consumed even if opening fails. Random access sources open at their origin
and preserve the caller's sequential cursor. A session owns its reader, decoder
and input cursor or probe replay state.
The source is disposed separately by its caller. Session operations and disposal
must not overlap. Frames already returned remain valid after the session is disposed.

## Resource budgets

Use `MediaOpenOptions.BufferBudgetBytes` or a supplied `MediaBufferAllocator`
to cap live media-buffer storage. `MaxPacketReads` and `MaxFrameReads` are
optional operation counts. Container and codec options expose more specific
budgets for applications that need them. Allocation grows with the data being
processed. Format field widths, managed buffer sizes and available memory
still determine whether an input can be represented.

## Random access sources

RandomAccessStreamByteSource requires a readable, seekable Stream. Its ReadAtAsync
and ReadExactlyAtAsync operations use offsets relative to the stream's initial
position and preserve its sequential cursor, including after a failed read.
Reads at or beyond the captured length return EOF; an exact read throws if the
requested range is truncated. The underlying stream must remain exclusively owned
by the source while it is in use. Reads and disposal must not overlap.

Random access to bytes alone does not provide video seeking. The selected
container and decoder must also support indexing and restart inspection.

RandomAccessCursorByteSource provides an independent sequential cursor over a
random access source, while preserving range reads and the source's own cursor.

## Buffer ownership

`MediaBufferAllocator` limits the total byte-array capacity currently held by its
leases. Allocation fails immediately if the requested storage exceeds that budget.
Buffers are zero-initialized. Callers can supply a `MemoryPool<byte>` to reuse storage.

```csharp
MediaBufferAllocator allocator = new(1024);

using WritableMediaBuffer writable = allocator.Allocate(16);
writable.Memory.Span.Fill(255);

using MediaBuffer pixels = writable.Publish();
VideoFormat format = new(2, 2, VideoPixelFormat.Rgba32);
using VideoFrame frame = new(format, pixels, format.CreateTightLayout());
using VideoFrame retained = frame.Retain();
```

The relevant namespaces are `Mediana.Core.Memory` and `Mediana.Core.Video`.
Publishing transfers ownership and invalidates the writable owner. Frames, packets
and audio frames retain their own read-only lease. `Retain` shares storage without
copying; every lease must be disposed independently. Slice returns an independent
lease over a logical range; the allocator still counts the complete backing array.

Writable owners are single-consumer objects. Borrowed `Memory` or `Span` views must
not be used after publication/disposal or concurrently with disposal. A retained
read-only lease permits independent ownership, not mutation. The API cannot revoke
a view previously obtained by a caller.

The budget covers allocations made through that allocator. It does not cap process
RSS, object metadata, stream buffers, third-party module allocations, or arrays
awaiting garbage collection. Custom modules must use the supplied allocator for
their media storage to participate in its accounting.

## Time, frames and execution

- `TimeBase` stores positive rational seconds per tick. Timestamps use signed
  64-bit values and checked 128-bit intermediate arithmetic. Rescaling requires an
  explicit rounding rule. Unknown timestamps are nullable; default time bases are invalid.
- Packets distinguish presentation and decode timestamps. Decoders must produce
  frames in presentation order. Constant frame rate is not assumed.
- Video supports explicit plane layouts, strides and color metadata. See
  [media processing](media-processing.md) and [RGBA resizing](rgba-resizing.md).
- Audio storage supports explicit channel order, native-endian PCM samples,
  planar/interleaved layouts and exact sample-count duration. WAVE PCM decoding,
  explicit channel matrices, storage conversion and streaming sinc resampling are
  available. See [audio recipes](audio-guide.md) and [audio seeking](audio-seeking.md)
  for codec support, priming and sample selection.
- A codec can accept several packets before output, or produce several frames
  from one packet. Completing input drains delayed output; resetting discards it.
  Input is borrowed for a call, retained input needs a separate lease, and output
  belongs to its caller.
- Execution is sequential and demand-driven. It does not prefetch unbounded queues
  or launch worker pools. One codec instance is not called concurrently.
- Cancellation is cooperative. Cancellation or decode failure makes the session
  terminal and releases decoder state; dispose the session to release reader state.
- `MaxPacketReads` counts all container reads, including seek candidate inspection,
  skipped streams and EOF
  checks. `MaxFrameReads` counts session reads, including EOF checks and frames
  consumed while selecting a timestamp. Both are optional positive work budgets;
  null, the default, permits complete media of any duration. Memory and format
  validation limits remain active. Work budgets are not timeouts.

No source or module is selected through reflection or runtime assembly discovery.
Libraries enable AOT/trimming analysis, and compiler/analyzer warnings fail the build.
Repository builds default to `OptimizationPreference=Speed` for Native AOT.
Applications consuming NuGet packages select this property in their own publish
project. It changes compiler optimization preferences and preserves the default
processor instruction-set requirement. See the [complete native stage comparison](native-aot-performance.md).
