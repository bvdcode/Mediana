# Clocked playback

[Documentation](README.md) · [Library integration](library-guide.md)

Use `OpenPlaybackAsync` to drive synchronized audio and video from an application clock. The application supplies elapsed media time and handles presentation. This example uses MPEG-1 Video and MPEG Layer II in a program stream. Register the corresponding readers and decoders for other inputs.

```csharp
using Mediana;
using Mediana.Codecs.Mp2;
using Mediana.Codecs.Mpeg2;
using Mediana.Containers.MpegTs;
using Mediana.Execution;
using Mediana.IO;

static async Task PlayAsync(string path, IAsyncEnumerable<TimeSpan> elapsedIntervals,
    Func<DecodedMediaFrame, CancellationToken, ValueTask> present, CancellationToken token)
{
    MediaEngine engine = new MediaEngineBuilder()
        .AddContainer(new MpegPsReaderFactory())
        .AddVideoDecoder(new Mpeg1DecoderFactory())
        .AddAudioDecoder(new Mp2DecoderFactory())
        .Build();

    await using RandomAccessStreamByteSource input = new(File.OpenRead(path));
    await using PlaybackSession player = await engine.OpenPlaybackAsync(input,
        new PlaybackOptions { AudioLead = TimeSpan.FromMilliseconds(60) },
        cancellationToken: token);

    await foreach (TimeSpan elapsed in elapsedIntervals.WithCancellation(token))
    {
        await player.AdvanceAsync(elapsed, present, token);
        if (player.HasEnded) { break; }
    }
}
```

Use the delta between consecutive clock readings, including elapsed time spent in callbacks. Pausing stops advances. Each advance delivers every frame due **before** its target. Audio can be queued ahead within a pass. The session drains delayed decoder output and waits until the final presentation interval expires. A large advance may deliver several pictures.

- The session borrows the source. A callback borrows each frame until it returns. To queue a frame, retain its audio or video and dispose that lease when done. Await callbacks and serialize all calls, including disposal. Dispose the session after a callback, read or seek fails.
- The source overload uses the shared byte pool. The live capacity of rentals counts towards `MediaOpenOptions.BufferBudgetBytes`. For a custom allocator or an existing index, pass an open `ContainerSession` to `engine.OpenPlayback(container, options)` before reading any packets. A successful transfer gives the player ownership. Packet and frame budgets include lookahead, decoder warm-up, rewinds and track changes.
- Each enabled kind defaults to its first available stream. Use `VideoStreamIndex` and `AudioStreamIndex` to select tracks or disable a kind with `EnableVideo` or `EnableAudio`. Both indexed and sequential readers support simultaneous playback. Frames need ordered timestamps and positive durations.
- `Position` is relative to `Origin`, the earliest selected presentation start. The origin may become known only when the first frames arrive. Frames keep source timestamps, clipped to presentation and seek boundaries. Pass duration may be unknown until the tracks drain.
- When `CanSeek` is true, `SeekAsync(position)` restarts decoding with the required preroll. The next advance presents the picture covering the target and audio from the first sample at or after it. Seeking to a known end stops playback.
- When `CanRewind` is true, `RewindAsync()` returns to the start. With `Loop = true`, an advance reaching the end carries remaining time into the next pass and increments `LoopCount`.
- To change soundtracks, pass an indexed, seekable audio stream index from `Streams` to `SelectAudioStreamAsync`. Pass null to mute when video is active. The video cursor and original clock stay in place. Flush any queued device audio when switching and both output queues when seeking.

## Play while data arrives

Register the progressive program stream reader for an MPEG-PS download or pipe.
The same clock and callbacks work with a non-seekable stream of unknown length.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new MpegPsReaderFactory(MpegSystemsReadMode.Progressive))
    .AddVideoDecoder(new Mpeg1DecoderFactory())
    .AddVideoDecoder(new Mpeg2DecoderFactory())
    .AddAudioDecoder(new Mp2DecoderFactory())
    .Build();

await using StreamByteSource input = new(download, leaveOpen: true);
await using PlaybackSession player = await engine.OpenPlaybackAsync(input,
    cancellationToken: token);
await player.AdvanceAsync(elapsed, present, token);
```

Each advance can wait for input, including decoder lookahead. Keep a pending read
open when the producer pauses. Returning zero bytes signals the end of input.
Use a cancellation token to interrupt the wait and dispose the session afterwards.

The player reads one sequence of packets, discards unselected tracks and retains
compressed packets for the other selected decoders. Interleaving, audio lead
and decoder lookahead determine how much storage is held. Widely separated
tracks can require substantial buffering. Set `MediaOpenOptions.BufferBudgetBytes`
to cap live buffer capacity. `MaxPacketReads` counts each underlying packet
read once, including skipped packets and the final end check. Draining a queue
uses no additional packet reads.

For [Matroska](matroska-ebml.md#sequential-input), forward playback uses the
stored block timestamps. For example, a picture at 42 ms on a millisecond
clock stays at 42 ms. An index can validate the whole track and recover a
regular 24000/1001 fps cadence, placing the same picture at 41.708 ms.

Choose tracks at open time. Track switching and nonzero time seeks require
an index. A forward-only stream cannot rewind. See the
[streaming measurements](performance/results/2026-12-15-ps-streaming/README.md).

## Replay a download

Use `AppendableByteSource` to read a growing download and return to its beginning.
The producer calls `Append(chunk.Span)` as each chunk arrives. After the final
chunk, call `Complete()`. On a failed download, call `Complete(error)` instead.
Readers can drain the buffered prefix before they encounter the error.
Opening and advancing may wait for more bytes, so keep the producer running
independently of the reader.

The following consumer uses the progressive MPEG-PS engine above. Keep the source
alive until both the producer and consumer finish.

```csharp
static async Task ReplayAsync(MediaEngine engine, AppendableByteSource input,
    Func<DecodedMediaFrame, CancellationToken, ValueTask> present, CancellationToken token)
{
    await using PlaybackSession player = await engine.OpenPlaybackAsync(input,
        cancellationToken: token);
    TimeSpan preview = TimeSpan.FromMilliseconds(250);
    await player.AdvanceAsync(preview, present, token);
    if (player.CanRewind)
    {
        await player.RewindAsync(token);
        await player.AdvanceAsync(preview, present, token);
    }
}
```

`CanRewind` allows `RewindAsync()`, `SeekAsync(TimeSpan.Zero)` and looping
even when `CanSeek` is false. Progressive playback reopens the reader on the
same bytes and recreates the selected decoders. Indexed playback uses its
existing seek path. Both keep the original read budgets. After a rewind,
discard any audio or pictures queued for the previous pass.

The source retains **all** appended bytes until disposal. `BufferedLength`
counts the available prefix. `Length` becomes known after successful completion.
One reader can run concurrently with a producer. A read beyond the available
prefix waits for data, completion or cancellation. Source reads and range
reads share that single-reader contract.

The default source rents 64 KiB blocks from the shared pool. Supply a
`MediaBufferAllocator` and optionally a smaller `blockSize` to bound retained
capacity. A failed reservation leaves the prefix unchanged. The source has
its own budget unless you pass the same allocator to
`engine.OpenContainerAsync(input, allocator, options, token)` and transfer
the resulting session to `engine.OpenPlayback(container)`. For long streams
that never replay, use `StreamByteSource` to avoid retaining the download. See the
[replay and memory measurements](performance/results/2026-12-15-growing-input/README.md).

## Seek within a download

For MPEG-PS, use the indexed engine from the first example with
`new MpegPsReaderFactory()`. Open a snapshot of the bytes received so far.
The player builds one index for all requests on that snapshot.

```csharp
using Mediana.Core.Video;

static async Task PreviewAsync(MediaEngine indexedEngine, AppendableByteSource download,
    IEnumerable<TimeSpan> positions, Func<VideoFrame, Task> display, CancellationToken token)
{
    await using IRandomAccessByteSource snapshot = download.OpenSnapshot();
    await using PlaybackSession player = await indexedEngine.OpenPlaybackAsync(snapshot,
        new PlaybackOptions { EnableAudio = false }, cancellationToken: token);
    foreach (TimeSpan position in positions)
    {
        using VideoFrame? picture = await player.SeekFrameAsync(position, cancellationToken: token);
        if (picture is not null) { await display(picture); }
    }
}
```

The snapshot borrows storage from the download. Keep the download alive.
Its progressive reader can continue or wait for input independently. The
snapshot has a fixed length and never waits for later bytes. To include
later data, open a new snapshot and player. Each opening indexes the prefix
again. For synchronized playback leave audio enabled and use `SeekAsync` or
`SeekFrameAsync` followed by `AdvanceAsync`.

While `snapshot.IsPartial` is true the indexed MPEG-PS reader stops at an
unfinished system packet. The MPEG-1/2 picture index holds back pictures
whose display order still depends on future B pictures. The MP2 index
includes only complete audio frames. A very early snapshot may lack enough
data to open a player. A target beyond the indexed pictures returns no
frame with `AtOrAfter`. After `Complete()`, new snapshots use the ordinary
end-of-file checks and include the final reference picture. See the
[buffered seek measurements](performance/results/2026-12-19-buffered-ps-seeking/README.md).

## Show one frame and continue playing

Use `SeekFrameAsync` to display a picture immediately while paused. The
returned frame belongs to the caller. Its presentation timestamp sets the
audio cursor and the new `Position`. The next advance presents subsequent
pictures without repeating this one.

```csharp
using Mediana.Core.Video;

static async Task ShowAsync(PlaybackSession player, TimeSpan target,
    Func<VideoFrame, Task> display, CancellationToken token)
{
    using VideoFrame? picture = await player.SeekFrameAsync(target,
        PlaybackFrameSelection.PreviousRandomAccess, token);
    if (picture is not null)
    {
        await display(picture);
    }
}
```

| Operation | Picture at a request between frames | Playback resumes from |
| --- | --- | --- |
| `SeekAsync` | The next advance delivers the picture covering the request, clipped at the request | Requested position |
| `SeekFrameAsync` with `AtOrAfter` (default) | First picture starting at or after the request | Selected picture time |
| `SeekFrameAsync` with `PreviousRandomAccess` | First visible picture from the preceding codec-verified restart, or the first visible picture at the start | Selected picture time |

Both frame selections require an active video track and seekable cursors.
An editor can use `PreviousRandomAccess` while dragging, then `AtOrAfter`
on release. If no picture is available, the method returns null and seeks
remaining audio to the request. A request at or past a known end stops the
session. Flush any queued output when seeking.

Playback positions use the nearest `TimeSpan` tick with ties rounded to even.
Frame selection compares positions on that clock. The returned picture retains
its original presentation precision, including edits. Audio resumes with the
first sample at or after the selected picture's precise timestamp.

## Change tracks and timing

- Call `SelectVideoStreamAsync(index)` with a seekable video stream from
  `Streams`. Use null to turn off video while keeping audio. At least one
  track must remain enabled. The replacement uses the same index, budget,
  original clock and edit settings. Discard previously queued video and
  check the new frame format. Queued audio continues without a restart.
- Set `player.AudioLead` between calls to change when subsequent PCM blocks
  are delivered. Positive values queue ahead, zero follows the picture clock
  and negative values delay output. Already delivered samples are never
  replayed. A delay extends `Duration` when the audio tail ends after video.
  Timestamps are unchanged. Use the presentation position when seeking.
- Set `player.Loop` before reaching the end of a seekable session. Changing
  the flag leaves the current pass and `LoopCount` intact. Call
  `RewindAsync` to start an already ended session again.

See [playback and seek measurements](performance/results/2026-12-15-playback-controls/README.md).

## Stereo from two mono tracks

For a recording with separate left and right channels, select the two
mono streams explicitly. Use container stream indices. The tracks can have
different packet sizes or sample formats but must share a constant sample rate.

```csharp
PlaybackOptions options = new() { AudioStreamIndex = 1, RightAudioStreamIndex = 2 };
await using PlaybackSession player = await engine.OpenPlaybackAsync(input, options);
```

Each audio callback receives interleaved float32 samples in left, right order.
The frame carries the left stream index. `AudioStream` and `RightAudioStream`
identify the two sources. Presentation timestamps align the channels. If only
one track has samples at a given time, the other channel is silent. When both
tracks have a gap, playback advances to the next timestamp. Decoder and I/O
errors propagate to the caller.

On indexed inputs, change the pair with `SelectStereoAudioAsync(leftStreamIndex, rightStreamIndex)`.
`SelectAudioStreamAsync(index)` returns to a single track in its native decoded
format. Both operations preserve the current playback position.

## Video edits between frames

For an MP4 cut between two presentation timestamps, the default player shows
the remainder of the picture covering the cut. A raw `VideoSession` returns all
decoded frames, including preroll. To start both APIs with the first picture
whose timestamp falls inside the edit, use the same input option.

```csharp
MediaOpenOptions inputOptions = new() { AlignVideoToFirstFrame = true };
await using PlaybackSession player = await engine.OpenPlaybackAsync(input, inputOptions: inputOptions);
```

For direct reads, pass `inputOptions` to `engine.OpenVideoAsync(input, inputOptions)`.
With an existing index, pass the option when opening the container. Use
`Mp4TimestampMode.LinearMovie` on the MP4 reader to place both tracks on the
movie clock.

The selection uses the original start-inclusive, end-exclusive interval.
The first included picture moves to the declared start, and all later pictures
move by the same amount. Initial track delays and the spacing of variable-rate
frames are preserved. Audio keeps its own timing. Seeking uses the adjusted video
clock. For frame-only H.264 in MP4 with an `avc1` sample entry, the first seek
uses the packet index to determine the shift without decoding the opening group.
When packets can represent separate fields or change configuration in-band,
the decoder supplies the first picture instead. Indexed video still requires
a validated restart point for preroll. An edit
with no included picture produces no video. The option leaves packet timestamps
and tracks without a declared presentation interval unchanged.

After a seek, `ReadFrameAtOrAfterAsync` and clocked playback can skip reconstruction
of non-reference H.264 B pictures whose indexed display intervals end by the
requested time. Playback retains the picture covering that time. Calling
`ReadFrameAsync` directly after the seek still returns available preroll.
