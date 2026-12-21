# Indexed video intervals

`IIndexedPacketTimingReader` exposes presentation time, decode time, packet duration
and the container sync flag without reading compressed payload or changing packet
cursors. MP4 and Matroska implement it. Unknown fields remain null. Container sync
flags alone do not establish codec restart safety.

`VideoSegmentPlanner.Create` and `ContainerSession.PlanVideoSegments` produce
presentation-aligned encoding intervals from indexed complete video access units.
The planner sorts timestamps in presentation order, including B-picture reordering.
Cuts select the first unit at or after successive target multiples from the initial
presentation time. They do not repeatedly add a rounded segment duration. Targets
shorter than a frame produce one interval per unit, rather than empty intervals.
The final interval uses the last unit's known presentation duration. Missing final
duration or duplicate/missing presentation timestamps are rejected.

```csharp
await using ContainerSession input = await engine.OpenContainerAsync(source, allocator, new());
using VideoSegmentPlan plan = input.PlanVideoSegments(videoStreamIndex,
    new MediaDuration(6, new TimeBase(1, 1)), allocator);

foreach (int index in requestedSegments)
{
    await using Stream destination = OpenDestination(index);
    await engine.ProcessIndexedAsync(input, destination, "mpegts", tracks, allocator,
        new MediaProcessingOptions { Selection = plan[index] }, cancellationToken);
}
```

Keep the container open for the lifetime of the requests. Calls on one container
run serially and may request intervals in any order. For a single video encoding track
with `VideoIntervalAlignment.CompleteFrames`, adjacent requests reuse the decoder,
its packet cursor, reference pictures and one boundary frame. Each output starts
a new encoder and writer, so output size or encoder settings can change between
windows. Forward jumps reuse the current decode position unless a later
codec-validated access point saves packet reads. The comparison uses packet
order because display reordering can put the decoder ahead of the boundary
timestamp. Repeats and backward jumps restart from the index.
Decoder allocations are charged to the open container and per-operation read
limits restart for each request. Set `MediaProcessingOptions.ReuseVideoDecoder`
to false for independent decoding and release at the end of the request.
Cancellation releases that request's processing state, so a later call can reuse
the index. Discard incomplete output from an interrupted call.

`MediaTimeRange` is an exact half-open interval. It allows negative presentation
times and does not change the timeline origin. Its bounds share one clock, and its
duration is derived from them. `TimeBase.Common` represents complete input clocks;
`MediaTimestamp.ReduceClock` removes unused denominator factors from an actual time.
The planner derives its common clock from actual indexed times and final duration,
preserving exact values without retaining unnecessarily fine source precision.

Both sorting workspace and the returned `VideoSegmentPlan` belong to the supplied
allocator. Dispose the plan to release its storage. Copied interval values survive
plan and source disposal. Planning retains clock metadata, not compressed media or
decoded pixels. Its cost depends on the packet index size.

`AvcHlsTranscodeSession.Create` has a target-duration overload that uses this planner.
Its encoded output uses the plan's exact common clock. The explicit-window overload
retains the source stream clock. Both paths validate windows and codec configuration
without reading source payload. A discontinuous request seeks to a validated
decoder restart, discards preroll and encodes the selected interval. Consecutive
requests can resume decoding. Resizing and precision preparation use `VideoPreparation`.

These intervals are for encoding. Compressed copy additionally needs validated
codec access points and dependency closure. The on-demand AVC session uses the
shared audiovisual interval operation and can preserve an accompanying AAC track
on its original packet grid.

An open indexed container can also export a video preview using its existing
index and allocator. The timestamp selects the first frame at or after the
requested elapsed presentation time. The video stream's display transform,
sample aspect ratio and color use the same policy as source-based previews.

```csharp
await engine.ExportPreviewAsync(input, destination, pngEncoder, new()
{
    Input = new() { StreamIndex = videoStreamIndex, Request = new() { Time = elapsed } },
    MaximumWidth = 640
}, cancellationToken);
```

`engine.InspectRandomAccessAsync(input, videoStreamIndex, packetIndex)` checks
an individual indexed video packet. For length-prefixed H.264 in MP4 and
Matroska it reads NAL headers and slice-header ranges, skipping slice data.
`Independent` confirms a frame IDR under the opening configuration and
parameter sets in the access unit. `NotIndependent` identifies a non-IDR
picture or a packet without a picture. `Inconclusive` covers readers without
packet ranges, Annex B, and syntax or configuration that cannot be certified
from the inspected ranges. MP4 `avc3` requires the referenced parameter sets
in the inspected access unit. The result does not validate residual data.
Use `PacketCopyRequest` to check the whole copy interval, including its closing
boundary and whether its packets are contiguous in decode order.

After opening MP4 or Matroska, size queries use the index. Each inspection
range stays within the selected sample, excluding container framing. For a
1080p AVC test clip with four slices per picture, MP4 IDR inspection read
1,735 bytes of the 53,872-byte sample in six reads.

With a source that fulfills each read in full, reading up to eight bytes at offset
one from every packet in `movie-two-audio.mkv` read 1,140 bytes across 143
packets. The same operation on `aac-lace-ebml.mka` read 24 bytes across three
packets. Both measurements exclude the initial index construction.

## Verification

Managed tests cover 24, 30000/1001 and 60000/1001 frames per second, variable intervals,
reordering, negative offsets, short tails, nanosecond declarations with fractional
duration, sub-frame targets, cancellation, allocation failure and owned-plan lifetime.
Real MP4 and Matroska tests compare every indexed clock with sequential packets and
verify that metadata queries perform no payload reads. On-demand HLS tests request
segments in reverse/repeated order, compare complete independent decoded pixels and
clocks, and verify bounded source reads, cancellation and retry. The same indexed
planning/HLS path is exercised by the Native AOT suite.

A Release run transcoded a 51.50-second 5472×3648 H.264 AVI (275 frames,
two keyframes) to nine 1080×720 MPEG-TS segments on an Intel Core i5-12450H.

| CPU affinity | Wall time, 0.1.80 → 0.1.81 | Peak RSS, 0.1.80 → 0.1.81 |
| --- | ---: | ---: |
| Two distinct physical P-cores (CPUs 2,4) | 111.6 → 32.4 s | 518 → 414 MiB |
| Two SMT siblings on one P-core (CPUs 2,3) | 171.7 → 43.5 s | 510 → 413 MiB |

On distinct cores the first segment took 5.29 s for 6.18 s of video. The next
seven took 3.33–3.81 s each for 5.99 s of video. The 3.37 s tail took 1.85 s.
Source reads for the first three segments changed from 247/492/735 MB to
247/245/243 MB. All nine segments were byte-identical to 0.1.80. Independent
decoding recovered all frames with presentation times within one 90 kHz
transport tick of the input timeline after the muxer offset.

Packet duration and presentation order remain separate concepts. Matroska declares
block/default durations and defines missing block duration through subsequent display
order when no default exists; see [RFC 9559](https://www.rfc-editor.org/rfc/rfc9559.html).
Fragmented HLS requires consistent track clocks and independently decodable segment
boundaries; see [RFC 8216](https://www.rfc-editor.org/rfc/rfc8216.html).
