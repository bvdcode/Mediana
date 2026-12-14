# Audio recipes

[Documentation](README.md)

Open audio sessions, decode compressed audio and transform PCM through the public API. See [audio codec packages](packages.md#audio-codecs).

- [Reading WAVE audio](#reading-wave-audio)
- [G.722 payloads and WAVE](#g722-payloads-and-wave)
- [G.729 speech and BIT](#g729-speech-and-bit)
- [Reading AIFF audio](#reading-aiff-audio)
- [Decoding AAC-LC](#decoding-aac-lc)
- [Reading MP3 metadata, frames and pictures](#reading-mp3-metadata-frames-and-pictures)
- [Decoding MP3 audio](#decoding-mp3-audio)
- [Reading native FLAC metadata and pictures](#reading-native-flac-metadata-and-pictures)
- [Decoding native FLAC audio](#decoding-native-flac-audio)
- [Writing native FLAC](#writing-native-flac)
- [Processing PCM](#processing-pcm)

## Reading WAVE audio

Reference the `Mediana.Containers.Wave` and `Mediana.Codecs.Pcm` source projects:

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new WaveReaderFactory())
    .AddAudioDecoder(new PcmDecoderFactory())
    .AddAudioDecoder(new WaveCompressedAudioCodec(WaveCompressedAudioEncoding.ALaw))
    .AddAudioDecoder(new WaveCompressedAudioCodec(WaveCompressedAudioEncoding.MuLaw))
    .AddAudioDecoder(new WaveCompressedAudioCodec(WaveCompressedAudioEncoding.ImaAdpcm))
    .AddAudioDecoder(new WaveCompressedAudioCodec(WaveCompressedAudioEncoding.MicrosoftAdpcm))
    .Build();
await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
await using AudioSession session = await engine.OpenAudioAsync(source, 0);
using AudioFrame? frame = await session.ReadFrameAsync();
```

The namespaces are Mediana, Mediana.Codecs.Pcm, Mediana.Containers.Wave,
Mediana.Core.Audio, Mediana.Formats.Audio and Mediana.IO. Sequential byte sources are also supported.
Sessions borrow the source, own decoder/reader state, enforce cancellation and
configured resource limits, and return independently owned PCM frames. Frame PTS
and duration use exact sample counts. Random-access opening preserves the source cursor.

The reader supports one little-endian RIFF/WAVE `data` chunk, preceded by its
`fmt ` configuration. Integer PCM accepts 8/16/24/32-bit storage; IEEE float accepts
32/64-bit storage. The shared `Mediana.Formats.Audio.PcmConfiguration` describes standard WAVEFORMATEX
or WAVEFORMATEXTENSIBLE bytes, including valid precision and explicit channel order.
The decoder returns interleaved native-endian samples. Signed 24-bit input expands
to left-aligned signed 32-bit output; float bit patterns retain their precision.
Channel masks preserve the declared speaker order; unassigned channels remain discrete.

G.711 A-law and μ-law, 3-/4-bit IMA ADPCM, and 4-bit mono/stereo Microsoft ADPCM
produce interleaved native-endian PCM16.
An ADPCM `fact` chunk between `fmt ` and `data` supplies the exact decoded length, including
when the final block is padded. Register `WaveCompressedAudioCodec` through
`AddStreamMetadataReader` to probe sample rate and channel order without decoding.

Other metadata chunks are skipped within byte/chunk limits. Trailing chunks and padding
are checked when the stream is drained. RF64, RIFX, nested audio lists and
tag/artwork extraction are unsupported.
The `audio decode` command takes input, a raw PCM output path and `--stream`;
it reports the sample format, rate and channels needed to interpret its output.
It does not write a WAVE header. The output directory must exist; replacement of
an existing file requires confirmation or explicit `--overwrite` / `-y`. See the [WAVE fixtures](../tests/Mediana.Tests/Data/Wave/README.md)
for independent references and format definitions.

## G.711 payloads and indexed audio

`G711.ALaw` and `G711.MuLaw` encode signed PCM16 and decode codes to PCM16
or normalized floats. Block operations take disjoint source and destination
spans, preserve interleaving and write one output element per input element.

```csharp
G711 law = G711.MuLaw;
byte[] codes = new byte[pcm16.Length];
law.Encode(pcm16, codes);
law.Decode(codes, pcm16);
```

`G711EncoderFactory(law, samplesPerPacket)` groups frames on the sample clock.
Packet length counts samples per channel. Complete the input and drain the
encoder to emit a short final packet. Register a `WaveCompressedAudioCodec`
for the selected law to decode WAVE, AVI, AIFF-C, QuickTime and RTP audio.
Dynamic PCMA and PCMU mappings use the negotiated rate and channel count.

Use `PcmDecoderFactory` and `PcmStreamMetadataReader` for QuickTime sample
blocks and MP4 `ipcm` and `fpcm`. The reader interprets the declared byte order,
groups adjacent unit-duration samples on indexed tracks and retains the sample
clock for seeks. Compatible mode can identify packed 24-bit `ipcm` mislabeled
as 32-bit when fixed sample sizes and unit durations agree. The MP4 warning
handler reports the correction. Strict mode rejects the conflict.

## G.722 payloads and WAVE

Register `G722DecoderFactory` alongside `WaveReaderFactory` to open 64 kbps
G.722 RIFF/WAVE through the normal audio API. The decoder returns mono PCM16
at 16 kHz. Register the same factory as a stream metadata reader to probe
the decoded sample rate and channel layout.

For packetized audio, `G722Configuration` selects 48, 56 or 64 kbps and the
payload packing. Use `G722EncoderFactory` and `G722DecoderFactory` with
the audio codec contracts, or `G722PayloadEncoder` and `G722PayloadDecoder`
with caller-owned spans. Keep each codec instance for the consecutive packets
of one stream. Supply the sample count or packet duration to trim a padded
final code or packed byte.

Standard G.722 RTP uses the default 64 kbps octet-aligned payload, with an
8 kHz RTP clock for 16 kHz PCM. A 20 ms payload contains 160 bytes and
decodes to 320 samples. [RTP Audio/Video Profile](https://www.rfc-editor.org/rfc/rfc3551#section-4.5.2)

## G.729 speech and BIT

Register `G729BitReaderFactory` and `G729DecoderFactory` to open G.192 BIT
recordings with the common audio API. The decoder returns mono PCM16 at 8 kHz.
Register `G729EncoderFactory` and `G729BitWriterFactory` to write 8 kbps G.729 BIT
through `TranscodeAudioAsync`. Set `AudioTranscodeOptions.SampleRate` to 8000
and `Channels` to 1 to prepare the input. The CLI selects these settings for
BIT output.

```sh
mediana -i recording.wav speech.bit
mediana -i speech.bit decoded.wav
```

For packetized speech, pass whole 10-byte G.729 or G.729 Annex A frames to
`G729PayloadDecoder.Decode`, or register the same decoder with a stream described
by `G729Speech.CreateStreamInfo`. Each frame covers 80 samples or 10 ms. Preserve
the decoder instance across packets and use `Conceal` when the transport reports
missing frames. `G729PayloadEncoder` accepts consecutive 80-sample PCM16 blocks
and writes ten bytes per block. The audio encoder factory handles arbitrary input
block sizes and flushes the 40-sample analysis lookahead on completion. It reports
priming and final padding through `IAudioEncoderTiming`. BIT stores complete
coded frames, so both counts are outside the file's metadata. The codec covers
8 kbps speech and word-serial erasures. Annex B comfort-noise frames and other
G.729 bitrates remain separate codec modes. [RTP Audio/Video Profile](https://www.rfc-editor.org/rfc/rfc3551#section-4.5.6)

## Reading AIFF audio

`Mediana.Containers.Aiff` reads one `SSND` chunk from AIFF or AIFF-C, with exact
sample counts and timestamps. Add `AiffReaderFactory` to the container registry
and `AiffPcmDecoderFactory` or `AiffIma4Codec` from `Mediana.Codecs.Pcm` to the audio decoder registry.
The decoder shares PCM conversion with the WAVE path. Its `pcm.aiff` configuration
contains the four-byte FORM type followed by the complete `COMM` payload.

Supported input is mono/stereo signed integer AIFF with 1–32 bits of precision,
AIFF-C `NONE`, 16-bit `sowt`/`twos`, and big-endian `fl32`/`fl64`. Decoded integer
storage is native-endian and left-aligned; signed 8-bit input becomes unsigned
8-bit PCM. A positive integral sample rate must fit `AudioFormat`.

AIFF-C `alaw` and `ulaw` use one octet per channel and sample.
AIFF-C `ima4` uses one 34-byte packet per channel for 64 interleaved PCM16
sample frames. The reader expands the COMM packet count into decoded samples.
Register `AiffIma4Codec` as a stream metadata reader to inspect it without decoding.

The reader borrows the source, streams bounded packets and honors `SSND` offsets
and trailing block fill. `COMM` and the AIFF-C version chunk must precede `SSND`;
other chunk orders requiring a backwards read are unsupported. Unknown metadata
chunks are skipped within byte/count limits. Artwork and fractional sample rates
require additional handling. Audio channel layouts are mono and stereo.
Trailing chunks and padding are checked when the stream is drained.

The CLI detects AIFF by content for WAVE conversion, raw PCM, resampling and
waveform data:

```sh
mediana -i recording.aiff output.wav
mediana audio waveform recording.aiff waveform.json --gains 0.5 0.5
```

[AIFF references](../tests/Mediana.Tests/Data/Aiff/README.md) cover complete integer
and float sequences through the public session, including sample timing,
independent frame ownership and a 16 KiB media-buffer budget.

## Decoding AAC-LC

Reference `Mediana.Containers.Mp4` and the `Mediana.Codecs.Aac` source project:

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new Mp4ReaderFactory())
    .AddAudioDecoder(new AacDecoderFactory())
    .Build();
await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
await using AudioSession session = await engine.OpenAudioAsync(source, audioStreamIndex);
using AudioFrame? frame = await session.ReadFrameAsync();
```

The decoder accepts AAC-LC with indexed sample rates from 8000 to 96000 Hz,
standard channel configurations 1–7 and one `raw_data_block` per packet.
It returns 1024 native-endian interleaved float32 samples per channel per frame.
Mono is `front-center`; stereo is `front-left`, `front-right`. Packet PTS is
preserved, and frame duration is exactly 1024 samples. The decoder preserves
encoder delay and final padding. The final PCM count can therefore exceed the
original recording length. Explicit sample selection is available after decoding.
Multichannel PCM uses speaker-bit order, with the coded elements mapped to their
declared speakers. Configuration 7 is 7.1 wide: five front speakers, two back
speakers and LFE. Each channel retains its own overlap/window state; stereo tools
apply independently to each pair. Element types, counts and order must match the
configuration, with unique instance tags per type that remain stable until reset.

All eleven spectral codebooks, escape values, scalefactors, pulse data, long/short
sine/KBD windows, TNS, perceptual noise substitution, M/S and intensity stereo
are implemented. Mono/stereo SBR and mono-core parametric stereo reconstruct
high-frequency and stereo output through persistent filterbanks. Single-rate
output contains 1024 samples per channel; dual-rate output contains 2048.
`AacConfiguration` retains core parameters while `AudioFrame.Format` describes
the actual output. See [HE-AAC signaling, recovery and verification](he-aac-decoding.md).
Other spatial extensions, dynamic-range extensions,
coupling/program-configuration elements, 960-sample
frames and 7350 Hz are unsupported. Standalone ADTS input uses
`Mediana.Containers.Adts`; see [ADTS reading](adts-reading.md).
ADIF input is not implemented.
Unsupported tools and malformed input fail explicitly; failure or cancellation
requires reset or disposal. Reset clears overlap and noise state, so continuous
output requires decoding the preceding packets. Applications can set an
access-unit byte budget on the decoder factory. ADTS frame sizes are constrained
by the container's 13-bit length field.

Three complete real M4A sequences run through the same managed and Linux Native
AOT checks with a 128 KiB media-buffer budget. Two PNS-disabled sequences match
independent float PCM within `2e-6` for every sample (observed maximum error
`8.94e-8`). The PNS-enabled sequence uses channel/block and total-energy checks
because random sequences differ between decoders. Tests also verify all four
window sequences, both shapes, TNS, joint stereo, every PTS, retained-frame
ownership, cancellation, reset and partial allocation failure. Numeric tables and
equations follow ISO/IEC 13818-7:2004 and ISO/IEC 14496-3:2009; see the
[AAC references](../tests/Mediana.Tests/Data/Aac/README.md) for provenance and limits.

Five complete multichannel references cover configurations 3–7, including distinct
speaker signals, LFE, back-center, 7.1 wide and independent pair masks/windows.
Every Float32 sample matches independent decoding within `2e-6`; timestamps,
channel labels, EOF and retained-frame ownership are checked. See the
[multichannel references](../tests/Mediana.Tests/Data/AacMultichannel/README.md).
A separate stereo reference covers every window-sequence and sine/KBD shape
transition, plus independent/common window histories, against FAAD2. The complete
original 5.1 film track also matches FAAD2 on all 171,786,240 scalar samples;
[full-source accuracy and CPU/memory results](real-hd.md) include the observed
FFmpeg differences.

Two complete sequences also pass through explicit mono mixing, 400 Hz sinc
resampling, PCM16 quantization and streaming RMS/peak in managed and Linux Native
AOT execution. Every resulting PCM16 sample differs by at most one from processing
the independently decoded float reference, with matching sample counts, PTS,
durations and final partial level windows. This isolates the effect of AAC
decoding. A separate comparison with Cotton's waveform renderer is described below.

The same `audio decode` and `audio resample` commands accept supported M4A
inputs. Select the audio stream index explicitly:

```sh
dotnet run --project tools/Mediana.Cli -c Release --no-build -- audio decode tests/Mediana.Tests/Data/Aac/lc-stereo-44.m4a artifacts/aac.f32le --stream 0
dotnet run --project tools/Mediana.Cli -c Release --no-build -- audio resample tests/Mediana.Tests/Data/Aac/lc-stereo-44.m4a artifacts/aac-mono-400.s16le --stream 0 --sample-rate 400 --gains 0.5 0.5
```

## Reading MP3 metadata, frames and pictures

The `Mediana.Containers.Mp3` module reads MPEG-1/2/2.5 Layer III
files from a sequential source, including short reads and unknown source length.
It reads one leading ID3v2.3/v2.4 tag, text and original APIC picture bytes,
Xing/Info declarations and a final ID3v1 tag. The sample exposes:

```sh
dotnet run --project tools/Mediana.Cli -c Release -- probe mp3 input.mp3
dotnet run --project tools/Mediana.Cli -c Release -- cover mp3 input.mp3 cover.png --index 0
```

`Mp3Reader.OpenAsync` borrows the input. `ReadPacketAsync` returns one complete
Layer III frame with its own lease and continuous coded-sample PTS/DTS/duration;
Xing/Info is excluded from audio packets. Bitrate and padding may vary within a
stream. Frames may depend on previous main data through the bit reservoir, so
`IsKeyFrame` is unspecified. Coded timing includes codec delay and padding;
`CodedDuration` is declared by Xing/Info or available after a complete read.
The declared frame count is checked at EOF. `ByteCount` remains descriptive.

`TextFrames` preserves frame IDs, TXXX descriptions and values; v2.4 supports
multiple values. `Pictures` describes APIC bytes, and `ReadPicture` returns a
lease that survives reader disposal. Linked-picture URLs are returned as bytes
and never retrieved. `TrailingTag` becomes available after EOF and is kept
separate from ID3v2 text. Without a Xing/Info frame count, the metadata probe
counts frames on known-length random-access sources. It reads frame headers
without decoding audio or moving the packet cursor.

Metadata/frame sizes and counts are bounded. Unsynchronisation, grouping,
v2.4 data-length indicators and plain extended headers are handled. Compressed
or encrypted ID3 frames, extended CRC/update/restriction fields, ID3v2.2,
VBRI, free-format frame discovery, junk resynchronization, stream format changes,
seeking and container-level MPEG CRC verification are not supported.
The decoder below verifies MPEG CRCs and enables PCM and waveform export.
Explicit ID3 iTunSMPB presentation selection is available through the shared
prepared audio source. [Managed Layer III encoding and MP3 file output](mp3-encoding.md)
use the same registered reader/decoder pipeline; MPEG-TS supports complete MP3 frames.

The [MP3 reference corpus](../tests/Mediana.Tests/Data/Mp3/README.md) verifies every
packet's bytes and coded timing, text, picture contents, trailing tags and
ownership against independent evidence for MPEG-1/2/2.5, CBR/VBR and both ID3
versions. The speech fixture has separate CC BY 4.0 attribution.

## Decoding MP3 audio

Reference the `Mediana.Containers.Mp3` and `Mediana.Codecs.Mp3` source projects:

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new Mp3ReaderFactory())
    .AddAudioDecoder(new Mp3DecoderFactory())
    .Build();
await using AudioSession session = await engine.OpenAudioAsync(source, 0);
```

The decoder restores MPEG-1/2/2.5 Layer III at all nine standard sample rates,
mono, stereo, dual channel, intensity stereo and mid/side stereo. It handles the
bit reservoir, all Huffman tables, long/start/short/stop and mixed windows,
alias reduction, overlap-add and polyphase synthesis. Output is native-endian,
interleaved float32 PCM, with 1152 samples per MPEG-1 frame or 576 for MPEG-2/2.5.
Timestamps follow the input packets. Coded encoder delay and end padding remain;
LAME gapless trimming is not applied.

`Mp3DecoderFactory(maxFrameBytes)` bounds each complete encoded frame (4096 bytes
by default). Configuration contains the first four-byte header. Protected fields
are CRC-checked. The allocator accounts for reservoir, spectrum, synthesis history
and output storage. Retained output frames survive reset/disposal. Failure or
cancellation requires reset or disposal; reset clears all decoding history.
Seeking into reservoir-dependent frames requires decoding the preceding data.
Free-format input, format changes, de-emphasis and encoding are unsupported.

```bash
dotnet run --project tools/Mediana.Cli -c Release --no-build -- audio decode input.mp3 output.f32le --stream 0
dotnet run --project tools/Mediana.Cli -c Release --no-build -- audio waveform input.mp3 waveform.json --stream 0 --sample-rate 400 --samples-per-window 10 --gains 0.5 0.5
```

The [PCM corpus](../tests/Mediana.Tests/Data/Mp3/README.md#pcm-decoding) compares
complete real files and constructed all-rate stereo/window vectors with independent
sample references in managed execution and Native AOT. It documents the distinct
reference treatment of 8 kHz mixed windows and illegal low-rate intensity positions.

## Reading native FLAC metadata and pictures

The source `Mediana.Containers.Flac` module reads native files beginning with
`fLaC`. STREAMINFO supplies rate, channels, precision, block/frame bounds, total
samples and the stored decoded-audio MD5. A zero total sample count has unknown
duration. `Mediana.Formats.Audio.FlacConfiguration` preserves these declarations without decoding PCM
or verifying the MD5.

```csharp
MediaBufferAllocator allocator = new(32 * 1024 * 1024);
await using StreamByteSource source = new(File.OpenRead(path));
await using FlacReader reader = await FlacReader.OpenAsync(source, allocator);
IReadOnlyList<FlacComment> comments = reader.Comments;
IReadOnlyList<FlacPictureInfo> pictures = reader.Pictures;
using MediaBuffer picture = reader.ReadPicture(0);
await output.WriteAsync(picture.Memory);
```

The namespaces are `Mediana.Containers.Flac`, `Mediana.Core.Memory` and
`Mediana.IO`. The reader consumes the source from its current position and
borrows it through disposal. Comment spelling, UTF-8 values, repeated names and
file order remain available; compare comment names with `OrdinalIgnoreCase`.
Text decoding is strict. Original picture bytes have independent leases that
survive reader disposal and account for the complete picture metadata block.
Picture dimensions and media types are declarations, not image validation.
Media type `-->` exposes URI bytes without retrieving the resource.

`ReadPacketAsync` streams bounded compressed byte chunks in file order. They
have arbitrary boundaries and no frame timestamps/durations or key-frame flag;
a FLAC codec must recover actual frames and sample timing. The reader validates
metadata structure, block uniqueness, padding and seek-table entry ordering.
Application blocks and cuesheets are skipped; they are not interpreted. Limits
bound metadata bytes/blocks, individual text values, comments, pictures and packet
size. Media bytes use the supplied allocator. Cancellation/failure is terminal
and releases owned storage; concurrent operations/disposal fail explicitly.

Native metadata, exact compressed bytes and original PNG/JPEG pictures match
independent references on stereo musical and recorded-speech files, with 127- and
16384-byte chunk limits; Linux Native AOT executes the same verifier with 127-byte
chunks and a 128 KiB media-buffer budget. Parser checks include one-byte source reads, Unicode,
repeated comments, linked pictures, retained leases, malformed data, configured
limits, cancellation and concurrency. Source attribution and exact commands are
in the [FLAC reference documentation](../tests/Mediana.Tests/Data/Flac/README.md).
The original implementation follows [RFC 9639](https://www.rfc-editor.org/rfc/rfc9639.html).

```bash
dotnet run --project tools/Mediana.Cli -c Release --no-build -- probe flac tests/Mediana.Tests/Data/Flac/stereo-covers.flac
dotnet run --project tools/Mediana.Cli -c Release --no-build -- cover flac tests/Mediana.Tests/Data/Flac/stereo-covers.flac artifacts/flac-cover.png --index 0
```

The probe reads metadata only. Cover extraction publishes original embedded bytes
after successful processing; replacement requires confirmation or explicit
`--overwrite` / `-y`. URI pictures are
rejected by that sample. Custom channel masks and reserved metadata block
types are unsupported. The [Ogg reader](ogg-reading.md) handles FLAC in Ogg.
The managed and Linux Native AOT samples extract the original reference PNG/JPEG
bytes exactly and release all retained media buffers.

## Decoding native FLAC audio

Reference the `Mediana.Containers.Flac` and `Mediana.Codecs.Flac` source projects:

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new FlacReaderFactory())
    .AddAudioDecoder(new FlacDecoderFactory())
    .Build();
await using AudioSession session = await engine.OpenAudioAsync(source, 0);
```

The decoder accepts contiguous encoded chunks with arbitrary boundaries, starting
at the first audio frame. It restores constant/verbatim subframes, fixed predictors
of orders 0–4, LPC orders 1–32, partitioned Rice4/Rice5 and escaped residuals,
wasted bits, independent channels and all three stereo decorrelation modes.
It uses wide integer arithmetic for predictions and the 33-bit stereo side channel.
PCM is native-endian, interleaved `Signed32`, with the original 4–32-bit precision
left-aligned. The 1–8 default channel positions follow RFC 9639 and use the same
speaker names as the WAVE/AAC modules. Explicit masks matching the default layout
are accepted; other masks are unsupported.

Frame headers, reserved/forbidden syntax, CRC8/CRC16, zero padding, reconstructed
sample ranges and continuous frame/sample numbering are checked before output.
Frame timestamps start at sample zero. Fixed/variable blocking and final short
blocks are supported; when drained, known STREAMINFO sample totals must match.
Changing rate/channel count/precision mid-stream is unsupported. The decoder
validates frame CRCs and exposes the STREAMINFO MD5 as metadata.

`FlacDecoderFactory(maxFrameBytes)` can bound individual encoded frames. A
nonzero STREAMINFO frame limit also applies. Input packets retain their original leases. Encoded storage, prediction
workspace and returned PCM use the supplied media allocator. Calls must not
overlap. Failure/cancellation requires reset or disposal. Reset starts again at
frame zero; returned frames retain independent leases.

```bash
dotnet run --project tools/Mediana.Cli -c Release --no-build -- audio decode tests/Mediana.Tests/Data/Flac/stereo-covers.flac artifacts/flac.s32le --stream 0
dotnet run --project tools/Mediana.Cli -c Release --no-build -- audio waveform tests/Mediana.Tests/Data/Flac/mono-speech.flac artifacts/flac-waveform.json --stream 0 --sample-rate 400 --samples-per-window 37 --gains 1
```

The complete PCM from musical and recorded-speech 16-bit inputs, stereo and 5.1
24-bit files, and a 32-bit mid-side vector matches independent decoded bytes and
sample counts. One-byte encoded packets are checked. All 400 Hz PCM16 waveform
RMS/peak windows and timestamps for music/speech match their original WAVE sources
exactly. The shared decoder checks use a 512 KiB media-buffer budget and verify
retained frame ownership and full release. See the
[FLAC references](../tests/Mediana.Tests/Data/Flac/README.md) for provenance and commands.

## Writing native FLAC

Register `FlacEncoderFactory` and `FlacWriterFactory` to encode one interleaved
signed16 or signed32 PCM stream in the default FLAC channel order. For explicit
precision below the PCM storage width, provide left-aligned samples with zero
padding. Supply a reader whose frames use a continuous sample clock.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddAudioEncoder(new FlacEncoderFactory())
    .AddContainerWriter(new FlacWriterFactory())
    .Build();
using IMediaEncoder<AudioFrame> encoder = engine.CreateAudioEncoder(
    "flac", pcmFormat, new TimeBase(1, pcmFormat.SampleRate), allocator);
await using IContainerWriter writer = engine.CreateContainerWriter(
    "flac", destination, [encoder.Stream], allocator);
await MediaOperations.EncodeAudioAsync(readPcmFrameAsync, encoder, writer);
```

Use `new FlacEncoderFactory { EnableLinearPrediction = true }` to evaluate a
linear predictor fitted with a Welch window. The encoder compares the actual
residual bit cost with fixed prediction. The option uses more CPU and encoder
workspace. [Compression and performance](performance/results/2026-12-12-flac-welch/README.md)

The writer sends each encoded frame directly to the destination. Completion
records the total sample count and frame-size range in a seekable file. A
forward-only destination gets the STREAMINFO supplied by the encoder, which
leaves those values unknown. The encoder leaves the PCM MD5 unspecified.
The writer records the speaker mask in a Vorbis comment. The caller owns the
destination stream. [FLAC framing, RFC 9639](https://www.rfc-editor.org/rfc/rfc9639.html#section-8)

## Processing PCM

The `Mediana.Processing.Audio` namespace provides independent processing steps.
`AudioTrimmer` skips a caller-specified number of decoded samples and optionally
selects an exact sample count. It pulls owned frames, retains complete blocks
without copying their PCM and copies partial boundary blocks into its allocator.
Every returned frame has an independent lease; complete blocks remain charged
to their original allocator. It keeps no recording-sized history. Interleaved and
planar PCM retain their format, channel order and exact sample bytes. A null count
reads through EOF; a finite requested range must exist completely. A zero count
returns EOF without reading. Original timestamps remain continuous unless the
caller supplies an explicit output origin. It stops reading at the selected end;
the source remains borrowed and must still be disposed by its owner.

`AudioTrimmer.CreateTimeWindow(readFrame, start, end, allocator)` selects sample
instants in a half-open presentation-time interval. It uses exact rational clocks,
keeps the original sample grid and timestamps, and selects the available PCM
without adding silence. Apply container edits before selecting movie time. Known,
continuous input timestamps are required; seeking and codec restart state belong
to the input session. See [audio/video intervals](audiovisual-windows.md) for
a complete H.264/AAC-to-MPEG-TS example.

`AudioFrame.RetainWithTimestamp(timestamp)` retains immutable PCM with an explicit
known or unknown timestamp. Sample count, duration and the original frame remain
unchanged. Audio trimming uses this operation when a complete block needs a new
output origin. See the [complete audio-window comparison](audio-window-storage.md).

`Mp4AudioSampleRange.FromEditList(track, decodedSampleRate)` translates one
explicit unit-rate media edit, optionally preceded by an empty edit, into a PCM
range and the first sample's movie presentation time. It selects sample instants
in the half-open edit interval using exact rational arithmetic. Leading empty
edits shift the returned PTS without generating silent PCM. Missing or nonlinear
edits and unsupported exact clocks fail explicitly; codec delay and roll groups
are not inferred. Range indices count from media time zero, so decode preceding
packets from that point before applying the range; arbitrary seeking needs
separate decoder preroll handling. MP4/MOV AAC-LC sessions provide
[`AudioSession.SeekAsync`](audio-seeking.md); after seeking, select time
windows on the mapped clock instead of reapplying a media-zero sample index.
`GetPresentationEnd(decodedSampleRate)` returns the first excluded sample instant
on that movie grid after the exactly selected sample count, including when the
declared edit ends between samples. The audiovisual interval sample composes indexed audio
restart, exact edit selection and the requested time window.

```csharp
Mp4AudioSampleRange range = Mp4AudioSampleRange.FromEditList(track, decodedSampleRate);
await using AudioTrimmer trimmer = new(session.ReadFrameAsync,
    range.StartSample, range.SampleCount, allocator, range.PresentationTime);
using AudioFrame? frame = await trimmer.ReadFrameAsync();
```

Pass `null` instead of `range.SampleCount` to remove only the leading samples.
These policies differ: on the stereo AAC reference, ordinary FFmpeg decoding
returns 16384 samples after removing priming, while the exact edit selects 16317.
Both complete results are checked against independent decoding in managed and
Linux Native AOT execution. The exact edit also feeds the complete mono 400 Hz
PCM16 and RMS pipeline; its samples and levels match processing of the independently
decoded and cropped reference, including both edges. Edit-list time is distinct from AAC frame duration;
see Apple's [explicit encoder-delay representation](https://developer.apple.com/documentation/quicktime-file-format/using_track_structures_to_represent_encode_delay_explictly).

`Mp4TrackInfo.RecoveryGroups` exposes declared `roll`/`prol` recovery requirements.
`GetDistance(sampleIndex)` returns the signed distance for a zero-based encoded
sample index, including mapping runs and defaults. These counts are encoded
packets, distinct from PCM trimming and encoder delay. See
[MP4 recovery groups](mp4-recovery.md).

`AudioChannelMixer` takes an explicit output-by-input coefficient matrix and channel
labels. It preserves finite headroom in interleaved Float64 or Float32 output, without implicit
speaker mapping, gain normalization or clipping. `AudioSampleConverter` changes
native-endian sample representation and planar/interleaved storage. Integer output
saturates and rounds to nearest even without dithering; processing rejects NaN,
infinity and values that exceed finite target float storage. Both operations borrow
the input frame and return an independently owned frame with preserved timing.

`AudioDownmix.CreateMono` and `CreateStereo` construct explicit normalized matrices
for named front/center/surround speakers, with LFE omitted. A common attenuation
preserves stereo balance and bounds unit input peaks. Float32 output feeds an
encoder directly. See [channel policy, API and complete-source verification](audio-downmix.md).

`AudioLevelAccumulator` emits fixed-size mono RMS/peak windows with sample counts,
PTS and duration. Windows span input frame boundaries; `Complete` emits the final
partial window. A scaled energy sum supports finite floating-point headroom without
squaring overflow or underflow. Frames are borrowed, samples are not retained, and
levels are passed by value to a synchronous callback. Emitted windows are a prefix
if processing or the callback fails. Display normalization, tapering and waveform
rendering belong to the application.

`AudioWaveformReader` combines an explicit mono mix, resampling, optional sample
quantization and level accumulation behind `ReadLevelAsync`. Each call returns
one `AudioLevel`, or null at EOF. `AudioWaveformOptions` requires the target rate
and window size; its sample format defaults to float64, preserving finite
headroom. Selecting `Signed16` applies saturation and PCM16 quantization before
computing RMS/peak. The final partial window is returned with its exact count,
timestamp and duration. Returned levels contain no frame leases.

```csharp
await using AudioWaveformReader waveform = new(
    session.ReadFrameAsync, new double[] { 0.5, 0.5 },
    new AudioWaveformOptions(400, 40)
    {
        SampleFormat = AudioSampleFormat.Signed16,
        Resampling = new AudioResampleOptions
        {
            CutoffRatio = 0.97,
            BoundaryMode = AudioBoundaryMode.Reflect
        }
    }, allocator);
while (await waveform.ReadLevelAsync(cancellationToken) is AudioLevel level)
{
    ConsumeLevel(level);
}
```

The reader also accepts an existing mono `AudioChannelMixer`, including
`AudioDownmix.CreateMono(inputFormat)`. It applies that matrix directly before
resampling; a stereo-output mixer is rejected. The
[complete file example](audio-waveform.md) registers WAV, MP3, FLAC and MP4/AAC
and writes streaming JSON without retaining the complete PCM recording:

```bash
dotnet run --project samples/Mediana.Sample -c Release -- --waveform input.flac > waveform.json
```

The [audio preview example](server-preview.md) opens a container once and
writes either an embedded PNG/JPEG cover or streaming waveform JSON:

```bash
dotnet run --project samples/Mediana.Sample -c Release -- --audio-preview input.mp3 cover.png waveform.json
```

The reader owns callback frames and filter storage, borrows the source and uses
the caller's media-buffer allocator. It keeps bounded processing history and one
pending level, independent of recording length. EOF, failure, cancellation and
disposal release owned storage. Failure or cancellation makes the reader terminal;
concurrent reads/disposal fail explicitly. It infers neither channel mapping nor
codec priming. To select a decoded range, pass `AudioTrimmer.ReadFrameAsync` as the
callback. Display shaping remains in the application. Managed and Linux Native
AOT checks cover independent WAVE/speech references and raw/exact-edited AAC.

`AudioResampler` pulls owned frames from an asynchronous callback and returns
interleaved float64. It uses a Blackman-windowed sinc low-pass filter before rate
conversion, a polyphase coefficient bank, bounded sample history and exact rational
positions. Cutoff, filter support, output block size and coefficient-byte limits are
configurable. The caller supplies an allocation budget. The input format and PTS
must remain continuous; unknown timestamps remain unknown. Filter lookahead delays
availability, while output timestamps retain the original timeline. `BoundaryMode`
defaults to `Zero`; `Reflect` mirrors sample positions around the first and last
sample instants without repeating endpoints. A single-sample recording repeats
that sample. Both modes use the same bounded history. Output contains
`ceil(input samples * output rate / input rate)` samples. Equal rates preserve the
samples without filtering.
The rate-conversion basis is described in
[Windowed Sinc Interpolation](https://www.dsprelated.com/freebooks/pasp/Windowed_Sinc_Interpolation.html).

The resampler owns frames returned by the callback and releases its history on drain,
failure or disposal. It borrows the callback's source; returned output frames survive
resampler disposal. Concurrent operations, discontinuities and unsupported exact
clock/filter dimensions fail explicitly. Managed and Linux Native AOT checks cover
tone amplitude, independent channels, exact counts/timestamps and output ownership;
managed checks also cover stop-band rejection, packet boundary invariance, early
disposal, cancellation, resource limits and invalid input.

The `audio resample` command takes input, an output path, `--stream`,
`--sample-rate` and space-separated `--gains` in source-channel order. It mixes to mono,
resamples and streams signed 16-bit little-endian PCM with no header. For stereo,
`--gains 0.5 0.5` selects an average; multichannel gains must be supplied explicitly. This
provides the PCM shape needed for a 400 Hz waveform. The complete mono mix →
resample → PCM16 → RMS path is checked on a real WAVE input and analytic tone energy
in managed and Linux Native AOT execution. AAC-LC supplies compressed input
for the same processing steps. Other compressed audio, cover art in other
containers and Cotton integration remain open.

An explicit `CutoffRatio = 0.97`, `BoundaryMode = Reflect` profile is checked
against independent mono 400 Hz PCM16 references for silence, endpoint impulses,
a synthetic musical signal, recorded speech and a fractional-duration recording.
Every sample, timestamp and RMS/peak window is checked in managed and Linux
Native AOT execution; the [corpus documentation](../tests/Mediana.Tests/Data/Waveform/README.md)
states the numeric bounds and speech attribution. General defaults remain 0.94
and zero extension.

A local comparison passed these five WAVE inputs and three AAC-LC M4A inputs
through Cotton's existing 150-pixel waveform renderer. For AAC it removed only
the explicit edit's leading samples, preserving final decoded padding to match
the existing application policy. Mediana's output had the same PCM length on all
eight inputs. The maximum sample difference was 34 PCM16 steps; alpha-silhouette
intersection over union ranged from 99.64% to 100%. The comparison supplied
Mediana PCM through a 400 Hz WAVE wrapper and independently verified byte identity
through the renderer's existing PCM decode step. Lossy WebP pixels differ; these
short inputs establish neither bit-identical rendering nor general media
equivalence. Application integration and the policy for the final remainder of
samples beyond Cotton's equal bar windows remain open.

The sample exports waveform data directly from supported WAVE, AAC-LC or native FLAC sources:

```bash
dotnet run --project tools/Mediana.Cli -c Release --no-build -- audio waveform tests/Mediana.Tests/Data/Waveform/speech.wav artifacts/speech-waveform.json --stream 0 --sample-rate 400 --samples-per-window 40 --gains 1
dotnet run --project tools/Mediana.Cli -c Release --no-build -- audio waveform tests/Mediana.Tests/Data/Aac/lc-stereo-44.m4a artifacts/aac-waveform.json --stream 0 --sample-rate 400 --samples-per-window 16 --gains 0.5 0.5
```

Arguments are input, a new JSON output, stream index, target rate, samples per
window and gains in source-channel order. The sample explicitly selects PCM16,
cutoff 0.97 and reflected boundaries. JSON includes RMS/peak, counts and rational
timestamps/durations; periodic flushes bound writer buffering. Output is published
only after successful completion. Existing destinations are preserved and failed
processing removes the temporary output. Like the PCM-export samples, it retains
complete decoded AAC frames, including priming/padding; application edit selection
is available through the library API. The same command runs with the Native AOT
sample executable.

Managed and Native AOT JSON outputs match on recorded speech and stereo AAC.
A local Linux x64 Native AOT run processed a generated three-minute 48 kHz stereo
WAVE into 72000 mono samples and 1800 level windows in 2.01 seconds, with an
observed peak RSS of 13056 KiB. All level counts/times matched an independent PCM
reference; maximum RMS error was `5.10e-6` and peak error one PCM16 step. This is
one resource observation, not a controlled throughput comparison.
