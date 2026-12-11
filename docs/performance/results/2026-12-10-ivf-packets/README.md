# IVF packet reading on FATE and UVG

[Container workloads](../../containers.md) · [IVF decoding comparisons](../2026-12-10-ivf-fate/README.md)

Mediana and FFprobe 6.1.1 read every packet from all 36 original FATE IVF
files and two IVF streams derived by stream copy from the UVG Bosphorus
inputs. Both produce the same packet sizes, payload SHA-256 hashes, signed
presentation times and reduced stream time bases as an independent traversal
of the original file headers. The 38 files contain 1,441 coded packets and
6,400,432 payload bytes.

| Corpus | Codec | Inputs | Packets |
| --- | --- | ---: | ---: |
| FATE | VP8 | 18 | 854 |
| FATE | VP9 | 1 | 10 |
| FATE | AV1 | 17 | 337 |
| UVG Bosphorus | AV1 and VP9 | 2 | 240 |

## Process comparison

Five fresh-process pairs alternate order on logical CPU 2 of an Intel Core
i5-12450H. Mediana `92203804` uses Linux x64 .NET 11 Native AOT. Each timed
process opens the IVF and writes each packet size, PTS and payload SHA-256,
followed by the time base. FFprobe disables stream-info discovery so the
operation measures the complete packet traversal and record writing. The
files fit in the warm filesystem cache. Values are median CPU milliseconds /
elapsed milliseconds / peak RSS MB.

| Input | Packets | Payload bytes | FFprobe | Mediana |
| --- | ---: | ---: | ---: | ---: |
| Original FATE AV1 Main all-intra IVF | 39 | 1,488,225 | 33.48 / 34.24 / 54.2 | 7.51 / 7.84 / 18.1 |
| Original FATE VP8 comprehensive IVF | 49 | 196,188 | 29.46 / 30.17 / 53.2 | 6.30 / 6.62 / 16.8 |
| Original FATE VP9 IVF with resolution change | 10 | 8,989 | 28.86 / 29.67 / 53.5 | 6.00 / 6.31 / 16.8 |
| UVG Bosphorus AV1 Main 8-bit 1920×1080 IVF | 120 | 1,423,333 | 34.12 / 34.84 / 53.9 | 7.67 / 8.03 / 18.2 |
| UVG Bosphorus VP9 Profile 3 12-bit 960×540 IVF | 120 | 1,560,457 | 33.47 / 34.20 / 53.5 | 7.80 / 8.12 / 18.4 |

[Inventory and expected record hashes](inventory.jsonl) · [Process measurements](measurements.jsonl) ·
[Complete output validation](validation.jsonl) · [Input identities and exact arguments](metadata.json)

## Reproduction

```sh
Mediana.OperationComparison ivf-packets input.ivf mediana.txt
ffprobe -v error -nofind_stream_info -show_data_hash SHA256 \
  -show_entries 'packet=pts,size,data_hash:stream=time_base:stream_disposition=' \
  -of csv=p=0 -o ffprobe.txt input.ivf
cmp mediana.txt ffprobe.txt
```

The FATE paths in the inventory are relative to the
[FATE suite](https://fate-suite.ffmpeg.org/). Prepare the UVG IVF files using
the [referenced stream-copy inputs and commands](../2026-12-10-ivf-fate/README.md#paired-complete-decode).
