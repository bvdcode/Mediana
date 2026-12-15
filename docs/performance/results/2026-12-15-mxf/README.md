# MXF packet reading

[Clip-wrapped AVC on delayed and in-memory sources](clip-headers.md)

[Paired mono playback and PCM interleaving](stereo-playback.md)

[AVC opening and frame selection in MXF and AVI](avc-opening.md)

[Subsequent AVC index measurements for MXF and AVI](avc-index.md)

[OP1a partition indexing, delayed reads and packet throughput](indexed-body.md)

[Direct packet delivery, AVC reordering and packet timing](../2026-12-15-avi/packet-delivery.md)

[MXF API](../../../mxf.md) · [Generated inputs](../../../../tests/Mediana.Tests/Data/Mxf/README.md)

.NET 11 Linux x64 Release Native AOT on a Core i5-12450H, affinity to
logical CPUs 6 and 7. Both implementations read a seekable memory stream
over the same bytes. Each iteration opens the container, selects all local
sound tracks, visits all packets to EOF and disposes the reader. Mediana
uses the shared array pool. The comparison uses ManagedCodecs.Containers
0.19.0. Separate processes ran eight warm-ups and seven batches of 100
iterations for the two longer clips and 500 for the other files.

Entries are Mediana / ManagedCodecs. Wall and process CPU times are
medians per iteration. Allocated bytes are measured across all threads.
Peak RSS includes runtime, input and idle pooled memory. The timings exclude
file I/O, codec decoding, hash calculations and fixture preparation.

| Source | Packets | Wall µs | CPU µs | Allocated bytes | Peak MiB |
|---|---:|---:|---:|---:|---:|
| OP1a AVC + PCM16, 720p25, 6 s | 300 | 246.9 / 206.8 | 246.9 / 206.8 | 196854 / 1997880 | 26.64 / 26.63 |
| OP1a MPEG-2 + two PCM24 tracks, 720p25, 5 s | 375 | 249.2 / 490.0 | 249.3 / 489.8 | 129305 / 5166200 | 27.60 / 29.37 |
| D-10 30 Mb/s + stereo PCM16, 3 pictures | 6 | 94.8 / 193.6 | 94.8 / 193.8 | 16391 / 780359 | 23.95 / 22.73 |
| OP-Atom MPEG-2, 96×64 | 25 | 15.8 / 26.2 | 15.8 / 26.2 | 17748 / 155872 | 23.14 / 23.24 |
| OP-Atom AVC, 96×64 | 25 | 29.5 / 20.6 | 29.5 / 20.6 | 40782 / 129064 | 23.42 / 23.04 |
| OP-Atom mono PCM24 | 3 | 8.4 / 15.3 | 8.4 / 15.3 | 10684 / 124288 | 22.89 / 23.88 |

The longer inputs are two transcodes of the same recorded scene. Both AVC
inputs have B pictures with zero temporal offsets in the MXF index.
Mediana also parses slice headers to recover presentation order. The two
readers return identical concatenated payloads but assign different AVC
timestamps. Opening alone took 153.1 / 70.8 µs and 25.6 / 18.2 µs on those
inputs. The extra opening cost remains measurable.

An earlier Mediana build doing separate BER length reads and retaining a
dictionary per metadata set took 285.2, 306.1, 108.0, 20.4, 39.2 and
14.4 µs respectively. The measured build combines common key and length
reads, groups header metadata reads, keeps slices of the original local
sets and skips clearing fully overwritten packet storage.

A separate check compared track payload SHA-256 values with FFmpeg 6.1.1
and ManagedCodecs on 12 files (806 packets). The additional cases were
OP1a AVC, 30000/1001 MPEG-2, and OP-Atom VC-3, ProRes, JPEG 2000 and DV.
All hashes matched. Against FFmpeg in display order, all 175 decoded AVC
pictures matched exactly. For MPEG-2 the maximum absolute error was two
levels in 8-bit YCbCr. Combined-plane PSNR was 66.13 dB on the 25-picture
synthetic clip and 72.45 dB on the 125-picture recorded clip.
