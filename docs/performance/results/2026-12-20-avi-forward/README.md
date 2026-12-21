# Forward seeks in long H.264 prediction chains

[Individual requests](runs.csv) · [Frame counts, transport clocks and hashes](checks.csv) · [Session behavior](../../../hls-on-demand.md)

With a single `MediaFile.OpenHlsAsync` session, skipping segment 3 reduced
the data needed for segment 4 from 1,180.27 to 479.54 MiB on G12 and
from 292.36 to 114.75 MiB on G32. The forward request resumes at the
first unread packet. It decodes required reference pictures in the gap
without scaling or encoding the skipped segment. If the decoder can restart
closer to the requested time, it uses that access point instead.

## Inputs and method

Both inputs contain 5472×3648 progressive H.264 in AVI, with no audio.
Frame and segment numbers start at zero.

| Input | Bytes | Pictures | Frames/s | IDR pictures | SHA-256 |
| --- | ---: | ---: | ---: | --- | --- |
| G12 | 2,104,458,076 | 275 | 267/50 | 0, 250 | `a9e4ad5c3b96a1bb41c90d066ce536d9eb38c4130329e4047fe9e56d33925239` |
| G32 | 446,946,612 | 45 | 1 | 0 | `91501c13f45dc430e899a02677fbea5d233ced12b07974e528b796f4d894a9dc` |

The Release client runs on .NET 11 under Linux x64 with CPU affinity
restricted to two physical P cores of a Core i5-12450H and
`DOTNET_PROCESSOR_COUNT=2`. Each digit sequence in the CSV denotes a
fresh session on a seekable file. For example, `0124` requests segments
0, 1, 2 and 4 in order. The `open` row measures session creation.
Segment timing includes `WriteSegmentAsync` and flushing the output
file. Input bytes and calls are measured at the stream boundary.
A cold request starts with a fresh decoder and an open index.
The OS file cache is shared across runs.

```csharp
await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new()
{
    SegmentDuration = TimeSpan.FromSeconds(6),
    MaximumWidth = 1920,
    MaximumHeight = 1080,
    VideoQuantizer = 32,
    BufferBudgetBytes = 256L << 20
});
foreach (int number in new[] { 0, 1, 2, 4 })
{
    await using FileStream segment = File.Create($"{number}.ts");
    await session.WriteSegmentAsync(number, segment);
    await segment.FlushAsync();
}
```

## Last request of each sequence

The two complete pairs ran in opposite orders, `b1` then `a1` and `a2` then
`b2`. Two additional pairs (`b3`, `a3`, `a4`, `b4`) measured just cold
segment 4 on both sources after opening and encoding G32 segment 1.
The table gives the median per version across all runs of each sequence.
`b` runs use Mediana.Auto 0.1.98 and `a` runs use the changes through
`434f50f2`. Wall time includes I/O. CPU is process time across both cores.
Shared host load varied during these runs. A separate output check overlapped the last
G32 requests in `a1`.
Read volumes and call counts were repeatable.

| Input | Sequence | Wall seconds before → after | CPU seconds before → after | MiB before → after | Read calls before → after |
| --- | --- | ---: | ---: | ---: | ---: |
| G12 | `01234` | 5.04 → 3.79 | 8.16 → 6.91 | 238.93 → 238.91 | 32 → 32 |
| G12 | `0124` | 16.24 → 7.41 | 29.55 → 13.32 | 1180.27 → 479.54 | 162 → 64 |
| G12 | `4` | 18.34 → 21.71 | 31.21 → 36.35 | 1180.27 → 1180.20 | 162 → 162 |
| G12 | `8` | 3.21 → 3.50 | 5.22 → 6.16 | 183.84 → 183.97 | 25 → 25 |
| G32 | `01234` | 0.94 → 1.67 | 1.68 → 2.19 | 57.37 → 57.37 | 6 → 6 |
| G32 | `0124` | 3.83 → 2.41 | 6.58 → 3.80 | 292.36 → 114.75 | 31 → 12 |
| G32 | `4` | 4.55 → 4.92 | 7.88 → 8.11 | 292.36 → 292.31 | 31 → 31 |
| G32 | `7` | 5.35 → 7.76 | 9.66 → 11.70 | 426.16 → 426.18 | 45 → 45 |

The opening slice selects the active sequence parameters. For progressive
video these supply the format without decoding an extra picture. Sparse
index reads avoid filling whole cache windows for isolated slice prefixes.
Opening G12 now reads 236,892 bytes instead of 22,834,774. Opening G32
reads 123,572 bytes instead of 10,011,091. Opening still inspects the
first slice of each picture to determine decode and presentation order.

The CPU and elapsed gains were consistent for the forward gap on both files.
Median cold segment 4 times increased by 3.37 s on G12 and 0.37 s on G32.
The number of reads for this segment stayed at 162 and 31 respectively.
Sequential segment 4 was faster on G12 and slower on G32. Host load
and timing variation make it difficult to attribute the differences on
paths that process the same packets.

The total for opening and reaching the end of segment 4 is identical for
`01234`, `0124` and `4` in the updated build. It is 1,237,770,091 bytes on
G12 and 306,633,740 bytes on G32. The last request in `0124` reads exactly
the sum of segments 3 and 4 in `01234`. This includes the boundary picture
retained for the next request. A cold seek to segment 4 still requires the
prediction chain from picture 0. A seek to segment 8 of G12 can start
at picture 250 and needs just the final 25 pictures. In a separate run
the jump from segment 4 to 8 read those same 25 pictures, while jumping
from 4 to 7 on G32 read only its 14 remaining pictures.

## Output and memory

All checked playlists and transport segments match the 0.1.98 output
byte for byte. FFmpeg 6.1.1 independently decoded each of 12 distinct
segments at 1620×1080, totaling 212 pictures. Each segment starts with
a keyframe. After the one-second transport offset, PTS and DTS agree with
the original AVI frame clock to within half a 90 kHz tick. The decoded
digest in the checks table hashes the concatenated lowercase SHA-256
hexadecimal frame hashes of the decoded YUV420P pictures.

The input cache, index and codec buffers share the 256 MiB allocator.
A separate check sampled `AllocatedBufferBytes` every millisecond during
`01248` on G12 and `01247` on G32. The largest observed charges were
196.94 and 172.77 MiB. After segment 4 each session held about 48.5 MiB,
including decoder references. All charges returned to zero on disposal.
Across the timed runs, the highest process RSS was 491.2 MiB before
and 453.1 MiB after. Process RSS also covers pooled memory after
lease disposal, runtime code and other allocations. The CSV records
cumulative process RSS peaks and per-operation managed allocations in bytes.
