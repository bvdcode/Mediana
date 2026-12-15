# Live media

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

## RTSP cameras over TLS

Use an `rtsps` address for RTSP 1.0 over TLS. The reader uses interleaved
TCP for control, media and reports. The default port is 322. Supply a
`NetworkCredential` separately from the address.

```csharp
using Mediana;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtsp;

MediaBufferAllocator allocator = new(bufferBudgetBytes);
RtspReaderOptions options = new() { Credentials = credential };
await using RtspReader camera = await RtspReader.OpenAsync(
    new Uri("rtsps://camera.example/stream"), allocator, options, cancellationToken);
await using VideoSession video = engine.OpenVideo(camera, allocator);
```

By default the platform checks the certificate chain and host name.
For a camera with a known certificate, set `ServerCertificateSha256` to
its SHA-256 fingerprint, obtained through a trusted channel. The value
contains 64 hex digits and may include spaces or colons. This setting
**replaces** the platform checks with an exact certificate match. Update
the fingerprint when the camera certificate changes.

The reader answers Basic and Digest challenges. It prefers SHA-256 Digest,
then MD5 Digest, then Basic. Digest supports session variants, legacy
challenges without `qop`, `auth` and `auth-int` for bodyless requests.
A changed stale nonce can trigger one retry during setup or on a keep-alive.
Plain `rtsp` does not encrypt credentials or media. Use TLS when supplying
credentials.

An `RTP/SAVP` track requires TLS and per-track MIKEY key transport through
the SDP media description or SETUP response. The reader accepts one SSRC
per track, AES_CM_128_HMAC_SHA1_80 and no master key identifier. It protects
receiver reports with the outbound traffic key. A failed secure negotiation
stops the session. DTLS key negotiation is outside this reader's scope.

## RTSP through HTTP or HTTPS

For a camera that supports QuickTime RTSP tunneling, keep the camera's
`rtsp` or `rtsps` address and select `RtspTransport.HttpTunnel`. The port
in the address is the camera's HTTP or HTTPS port. An omitted port uses
80 for `rtsp` and 443 for `rtsps`.

```csharp
using Mediana.Streaming.Rtsp;

RtspReaderOptions options = new()
{
    Transport = RtspTransport.HttpTunnel,
    Credentials = credential
};
await using RtspReader reader = await RtspReader.OpenAsync(
    new Uri("rtsps://camera.example:8443/live?channel=2"), allocator, options, cancellationToken);
```

The GET connection carries RTSP replies, RTP and RTCP. A second connection
to the same IP address carries requests and reports in a streaming POST.
Both use the same escaped path and query. HTTPS checks both certificates
using the [RTSPS trust settings](#rtsp-cameras-over-tls). The reader
ignores alternate server addresses and does not follow HTTP redirects.

Credentials apply to RTSP challenges inside the tunnel. The HTTP endpoint
must accept a paired GET and POST without a separate HTTP login. It must
return an unencoded, unchunked stream and support interleaved TCP.
Opening a tunnel never negotiates UDP. Use the same packet, audio, video
and live playback APIs as for a direct connection.

See [camera interoperability and startup measurements](performance/results/2026-12-15-rtsp-tunnel/README.md)
for direct and tunneled connections.

For a framework-dependent .NET client that needs a fast first picture,
try [publishing with ReadyToRun](performance/results/2026-12-15-live-start/README.md#video-startup).
It reduces compilation during startup and increases the application size.

## Protecting individual RTP and RTCP packets

`Mediana.Streaming.Rtp` exposes `SrtpSender` and `SrtpReceiver` independently
of RTSP. The existing constructors use AES_CM_128_HMAC_SHA1_80. To select a
negotiated suite, pass an `SrtpProtectionProfile` as the first argument. The
profile supplies the key length, salt length and packet overhead in bytes.

| SDP crypto suite | Master key | Master salt | RTP overhead | RTCP overhead |
| --- | ---: | ---: | ---: | ---: |
| AES_CM_128_HMAC_SHA1_80 | 16 | 14 | 10 | 14 |
| AES_CM_128_HMAC_SHA1_32 | 16 | 14 | 4 | 14 |
| AES_192_CM_HMAC_SHA1_80 | 24 | 14 | 10 | 14 |
| AES_192_CM_HMAC_SHA1_32 | 24 | 14 | 4 | 14 |
| AES_256_CM_HMAC_SHA1_80 | 32 | 14 | 10 | 14 |
| AES_256_CM_HMAC_SHA1_32 | 32 | 14 | 4 | 14 |
| F8_128_HMAC_SHA1_80 | 16 | 14 | 10 | 14 |
| AEAD_AES_128_GCM | 16 | 12 | 16 | 20 |
| AEAD_AES_256_GCM | 32 | 12 | 16 | 20 |

Use independent traffic keys for each direction and one context per SSRC.
Key exchange and profile negotiation belong to the application. The packet
API requires encryption, uses a zero key derivation rate and omits the
master key identifier. RTSP/MIKEY still uses AES_CM_128_HMAC_SHA1_80.

```csharp
using Mediana.Streaming.Rtp;

if (!SrtpProtectionProfile.TryParse(negotiatedSuite, out SrtpProtectionProfile? profile) || !profile.IsSupported)
{
    throw new NotSupportedException("The negotiated SRTP profile is unavailable.");
}
using SrtpSender sender = new(profile, localSsrc, sendKey, sendSalt);
using SrtpReceiver receiver = new(profile, remoteSsrc, receiveKey, receiveSalt);
int payloadBudget = datagramBudget - writer.HeaderBytes - profile.RtpOverhead;
```

- Use each context serially. Keep it across packets and dispose it at key
  rotation. Never restart indices with the same key and salt. Observe any
  earlier rekey deadline from the negotiation. The caller must account
  for all uses of the key across contexts.
- Give `ProtectRtp` or `ProtectRtcp` a writable buffer and the plaintext
  length. Reserve `profile.RtpOverhead` or `profile.RtcpOverhead` bytes
  after the plaintext. The constants on `SrtpSender` apply to the default
  suite. Send the returned length. Protect RTP in increasing sequence
  order and retain the protected bytes for retransmission.
- Pass exactly the received datagram to `TryUnprotectRtp` or
  `TryUnprotectRtcp`. A successful call returns the plaintext length in
  the same buffer. Discard packets that fail authentication or replay checks.
  Each traffic type has its own 64-packet replay window.
  `receiver.AuthenticationFailures` counts failed tag verifications.
  Malformed headers and replays rejected before authentication do not
  increment it. A rejected datagram stays unchanged.

See [profile interoperability, limitations and packet costs](performance/results/2026-12-15-srtp-profiles/README.md)
and [RTSPS measurements](performance/results/2026-12-15-srtp/README.md).

## RTCP reports and sender clocks

`RtspReader` tracks each selected RTP source and sends compound receiver
reports over the negotiated RTCP port or interleaved channel. The reports
use a random canonical name shared by tracks in one presentation. Set
`RtspReaderOptions.SendReceiverReports` to `false` for passive reception.
Local statistics and incoming sender reports remain available in that mode.

```csharp
using Mediana.Core;
using Mediana.Streaming.Rtsp;

await using RtspReader reader = await RtspReader.OpenAsync(address, allocator,
    cancellationToken: cancellationToken);
while (await reader.ReadPacketAsync(cancellationToken) is MediaPacket packet)
{
    using (packet)
    {
        if (reader.GetReceptionInfo(packet.StreamIndex) is { } info &&
            packet.PresentationTime is { } pts &&
            info.TryGetNtpTimestamp(pts, out ulong ntp))
        {
            ObserveClock(packet.StreamIndex, info.CanonicalName, ntp, info.Reception);
        }
        Consume(packet);
    }
}
```

A snapshot leaves the reporting interval open. The cumulative loss counter
includes duplicates and late arrivals, so it can be negative. Jitter measures
the variation in arrival times at the reader in RTP clock ticks, before UDP
reordering. A sender report associates one RTP timestamp with the sender's
64-bit NTP clock (32 bits of seconds and 32 fractional bits). With a common
sender clock, audio and video can be compared even when their RTP rates and
origins differ. Use timestamps within half a wrap of the latest report.
A missing or zero reference clock makes `TryGetNtpTimestamp` return false.
Packet timestamps and playback scheduling remain unchanged. For a relay,
check whether its sender reports preserve the source clock or substitute
arrival times. The latter can shift one track relative to another.
See the [two-track clock measurements](performance/results/2026-12-15-srtp/README.md#two-track-clock-correlation).

For direct RTP use, call `RtcpReceptionStatistics.RecordPacket` for each
arrival from the selected SSRC in arrival order, including duplicates.
Scale the local monotonic time to the RTP clock rate. Pass matching sender
reports to `RecordSenderReport`. At each reporting interval,
`TryTakeReport` returns a reception block if any packets arrived.
`RtcpPackets.WriteReceiverReport` accepts an empty span for a quiet interval.

A sender can capture its emitted payload counters with
`RtpPacketWriter.CreateSenderReport(ntpTimestamp, rtpTimestamp)`. Supply clock
readings for the same instant. `RtcpPackets.WriteSenderReport` writes that
report and an SDES canonical name to a caller-owned buffer. Both writers
accept up to 31 reception blocks per report. Iterate a compound datagram
with `RtcpPacket.TryRead`, advancing by `packet.Length` after each success.
See [RFC 3550 sections 6.4 and 6.5](https://www.rfc-editor.org/rfc/rfc3550#section-6.4)
and [RFC 7022](https://www.rfc-editor.org/rfc/rfc7022).

## RTP loss recovery

For unicast UDP, `RtspReader` requests missing packets when the server offers
`RTP/AVPF` and Generic NACK for the selected payload type or for `*`.
A track advertising only `nack pli` allows picture loss indications, which
do not request individual packets. Interleaved TCP uses reliable delivery.

```csharp
await using RtspReader camera = await RtspReader.OpenAsync(address, allocator,
    new RtspReaderOptions
    {
        Transport = RtspTransport.UnicastUdp,
        UdpReorderDelay = TimeSpan.FromMilliseconds(80),
        UdpNackDelay = TimeSpan.FromMilliseconds(10)
    }, cancellationToken);
```

`UdpReorderDelay` bounds the wait for a late original or a repair. The first
gap starts a timer. After `UdpNackDelay` (by default a quarter of the reorder
window), a compound receiver report requests the gaps still visible.
One early report replaces the next regular report. Further early feedback
waits for a regular report. The reader continues past unresolved gaps when
the window expires. A NACK delay at least as long as the window disables
requests. `SendReceiverReports = false` also disables outgoing feedback.

The reader accepts original packets and negotiated RTX on the same media
port. The RTX payload mapping must specify the selected payload type in
`apt` and match its RTP clock. An SDP `ssrc-group:FID` pair identifies the
repair source. Without that association, a repair for an outstanding request
establishes the RTX source. `GetReceptionInfo` reports original and RTX wire
statistics separately in `Reception` and `Retransmission`. A repaired frame
can therefore coexist with a nonzero loss count on the original source.

### Direct RTP and RTCP

- Use `RtpReorderBuffer.GetPendingNacks` for missing sequences in a reorder
  queue or `RtcpNack.Pack` for a list in transmission order. Write a Generic
  NACK with `RtcpFeedback.WriteNack`. Append feedback to a compound report
  unless the session allows reduced-size RTCP.
- Call `RtcpPacket.TryGetFeedback` on each packet in a received compound.
  Check the negotiated feedback type and target source before acting.
  `LostSequences` iterates the requested sequence numbers across wraparound.
- Store sent datagrams in a per-source `RtpRetransmissionBuffer` in sending
  order. The constructor reserves packet storage and index capacity against
  the allocator. `Store` copies a transient datagram so the sender can reuse
  its output buffer. For exact-length arrays that stay immutable, use
  `ForImmutablePackets`, `StoreImmutable` and `ClaimImmutable` for direct
  resending. A claim keeps the returned array alive independently of eviction.
- `Write` copies the original datagram to the destination. With a separate
  `RtpPacketWriter` for RTX, it wraps a plaintext original using the RTX
  sequence space. Protect the new packet after wrapping when transport
  protection is required. Both paths enforce retention, the minimum retry
  interval and a byte budget replenished by outgoing media.
- `WritePictureLossIndication` and `WriteFullIntraRequest` support explicit
  picture feedback. A FIR may target multiple senders. Use the same command
  sequence number for repeats. The caller controls the encoder response.

See [RFC 4585](https://www.rfc-editor.org/rfc/rfc4585),
[RFC 4588](https://www.rfc-editor.org/rfc/rfc4588) and
[RFC 5104](https://www.rfc-editor.org/rfc/rfc5104#section-4.3.1).

## Transport-wide arrival feedback

To report packet arrivals during RTSP reads, pass these options to
`RtspReader.OpenAsync`. The history size counts transport sequence positions,
including gaps. The allocator reserves storage when the first extension arrives.

```csharp
RtspReaderOptions options = new()
{
    Transport = RtspTransport.UnicastUdp,
    TransportFeedback = new(historyPackets: 2048, interval: TimeSpan.FromMilliseconds(100))
};
```

Reports require `RTP/AVPF`, `a=rtcp-fb` with `transport-cc` for the selected
payload or wildcard, and a matching `a=extmap` allowing the server to send
the extension. The original extension uses the configured interval.
The `transport-wide-cc-02` extension triggers a report only when the sender
requests one. Setting `SendReceiverReports = false` disables both modes.

For direct RTP, share one `RtpTransportSequenceWriter` across all media and
RTX writers on the same transport. Use the negotiated extension ID.

```csharp
RtpTransportSequenceWriter transport = new(extensionId, initialTransportSequence);
RtpPacketWriter video = new(videoType, videoSource, initialVideoSequence) { Transport = transport };
RtpPacketWriter repair = new(rtxType, repairSource, initialRepairSequence) { Transport = transport };
```

- With `-02`, set `video.NextFeedbackRequest = new(128, includeTimestamps: true)`
  to request the last 128 positions through the next emitted media packet.
  Reserve `video.HeaderBytes` before sizing the payload. RTX receives a fresh
  transport sequence and clears the original feedback request.
- Record packets in arrival order with `RtpTransportRecorder.Record` before
  playout reordering. Use a common monotonic clock. Call `TryWriteFeedback`
  until it returns false, immediately after a request in on-request mode.
  Each call fits a complete report in the supplied span. Append it last
  in a compound RTCP packet. `UnavailableCount` tracks history lost to eviction.
- Use `RtcpPacket.TryGetTransportFeedback` on each RTCP packet. Pass
  `includeTimestamps: false` for an untimed response. Iterate the borrowed
  statuses while the datagram is alive. The 24-bit reference clock uses 64 ms
  units. Add successive signed deltas in 250 µs units for received packets.
  The application can use these measurements directly or pass them to
  `RtpRateController`.

This is [transport-wide feedback](https://www.ietf.org/archive/id/draft-holmer-rmcat-transport-wide-cc-extensions-01.html)
(RTPFB format 15) with [RFC 8285](https://www.rfc-editor.org/rfc/rfc8285)
header extensions and optional [WebRTC feedback requests](https://webrtc.googlesource.com/src/+/refs/heads/main/docs/native-code/rtp-hdrext/transport-wide-cc-02/README.md).
[RFC 8888](https://www.rfc-editor.org/rfc/rfc8888) defines a separate format 11.

## Adapting a live RTP sender

Use one controller per transport and receiver. Share the transport sequence
across video, audio and RTX. Choose bit rates in bits per second. Size the
history for the number of packets in flight, including feedback delay and
reordering. The history is charged to the media allocator.

```csharp
using RtpRateController controller = new(250_000, 1_500_000, 3_000_000, 4096, allocator);
RtpPacer pacer = new(controller.TargetBitRate);
```

1. Before each send, call `pacer.TryReserve(bytes, now, out TimeSpan delay)`.
   On false, wait for the delay or a rate change, then retry with a fresh time.
   The pacer retains fractional credit, with five milliseconds of idle credit
   by default. Keep packet queuing and send order on a single sending loop.
2. After each successful send, call
   `controller.RecordSent(writer.LastTransportSequence.Value, bytes, sentAt)`.
   Include the same overhead in the recorded and paced byte counts. For a
   burst, submit a span of `RtpTransmission` values before processing feedback
   for those packets. Duplicate and expired numbers are ignored.
3. Pass authenticated feedback from the intended receiver in arrival order.
   Use the same monotonic clock for sends, feedback and pacing. The controller
   synchronizes calls by default. Use `singleThreaded: true` only if the
   application serializes all access, including disposal.
4. Apply rate changes on the sending loop and between codec calls. This
   example assumes one video source with rate control enabled, a 120 kbit/s
   reserve for all other traffic and a budget of 20,000 bits per picture.

```csharp
if (controller.TryUpdate(feedback, receivedAt, out RtpRateEstimate estimate))
{
    pacer.SetBitRate(estimate.TargetBitRate, now);
    if (RtpVideoTarget.TryAllocate(estimate.TargetBitRate, 120_000, 20_000,
        new FrameRate(5, 1), sourceFrameRate, out RtpVideoTarget target))
    {
        encoder.SetTargetBitRate(target.BitRate);
        SetCaptureCadence(target.FrameRate);
    }
    else
    {
        SuspendVideo();
    }
}
```

`SetCaptureCadence` and `SuspendVideo` represent application callbacks. Keep
the original media clock when adjusting capture cadence. See
[changing the H.264 target](h264-encoding.md) for buffer and encoder semantics.

The controller compares changes in send and arrival times across packet
groups. It estimates delivery from distinct timed arrivals, including reordered
packets. Untimed feedback contributes loss information only. Late arrivals can
correct losses until the interval closes. The normal interval defaults to
500 ms. A sharp throughput drop together with rapid queue growth or severe
packet loss can trigger an earlier reduction. This check spans multiple
reports when a single report covers too few packet groups. When both the
target and the measured delivery rate
clear the last congestion rate, a stable queue and low loss allow faster
recovery. The controller then checks feedback at intervals of up to 200 ms
when reports are available. Each increase is capped at 8%. A weak source
or untimed reports cannot confirm recovery. An estimate describes the
observations used for the decision, which can cover a shorter period than
the packet counts.

The sender must handle feedback timeout, peer identity, path changes and
restarts. Start new transport state when sequence or clock origins change.
The controller does not run a timer, enqueue packets or change a codec on
its own. For background see the [GCC design draft](https://www.ietf.org/archive/id/draft-ietf-rmcat-gcc-02.html)
and [interactive media congestion control requirements](https://www.rfc-editor.org/rfc/rfc8836).

## Linear PCM over RTP and RTSP

`RtspReader` accepts L16 over interleaved TCP and unicast UDP. Static RTP/AVP
payloads 10 and 11 carry 44.1 kHz stereo and mono respectively. For a dynamic
payload the SDP mapping sets the sample rate and channel count, for example
`a=rtpmap:112 L16/48000/2`. Register the PCM decoder from `Mediana.Codecs.Pcm`.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddAudioDecoder(new PcmDecoderFactory())
    .Build();
await using RtspReader source = await RtspReader.OpenAsync(address, allocator,
    new RtspReaderOptions { Transport = RtspTransport.UnicastUdp }, cancellationToken);
await using AudioSession audio = engine.OpenAudio(source, allocator, cancellationToken: cancellationToken);
using AudioFrame? frame = await audio.ReadFrameAsync(cancellationToken);
```

For direct RTP use `RtpAudioDepacketizerFactory` with `RtpTrackReceiver`.
`RtpPayloadDescription.GetStaticMapping` resolves static assignments for a
given media kind. The receiver converts big-endian wire samples to native
interleaved signed PCM16. A packet and its decoded frame share sample storage.
Dispose each independently. The channel labels in `frame.Format.Channels`
follow the RTP order or the negotiated RFC 3190 `channel-order`.
`RtpL16Format.HasCdPreEmphasis` reports signalled 50/15 µs pre-emphasis.
The samples retain that emphasis.

To send audio, construct `RtpL16Packetizer` from a live signed PCM16 frame or
an interleaved `ReadOnlySpan<short>` and channel count in the negotiated order.
Keep the source alive until the last payload is sent. Pass the space after the
RTP header to `TryWritePayload`. Each successful call writes whole channel
groups. Send the returned byte count, increment the sequence number once
and advance the RTP timestamp by the returned samples per channel, modulo
2³². The caller supplies the header and transport.

For raw PCM outside RTP, `Mediana.Formats.Audio.Pcm16` converts signed
samples to and from big-endian or little-endian bytes in caller-owned spans.

## Sending RTP datagrams

`RtpPacketWriter` writes a fixed RTP v2 header and a payload directly into
one caller-owned buffer. Keep a writer for the lifetime of a synchronization
source (SSRC). Choose a random initial sequence number, SSRC and timestamp
offset for a new source. Use the payload type negotiated for that stream.

For H.264 in MP4, read the length field width once from the track's AVC
configuration. Supply the SPS and PPS in SDP (`sprop-parameter-sets`) or
in-band. For complete Annex B access units use `lengthSize = 0`.

```csharp
using Mediana.Formats.Video;
using Mediana.Streaming.Rtp;

int lengthSize = H264Nal.ReadAvcLengthSize(stream.Configuration.Span);
RtpPacketWriter writer = new(payloadType, ssrc, initialSequence);
byte[] datagram = new byte[1200];

void SendAccessUnit(ReadOnlyMemory<byte> data, uint timestamp90k)
{
    RtpH264Packetizer sender = new(data, lengthSize, RtpH264PacketizationMode.NonInterleaved);
    while (writer.TryWriteVideo(ref sender, timestamp90k, datagram, out int written))
    {
        SendDatagram(datagram.AsSpan(0, written));
    }
}
```

Pass access units in decoding order. Use each picture's presentation time
in the 90 kHz RTP clock, including the initial offset and wrapping at 32 bits.
Keep the input alive until the loop finishes and complete each send before
reusing the buffer. Size it for the full RTP datagram, leaving space on the
network path for transport, IP and any protection overhead.

For H.264 with SDP `packetization-mode=1`, the sender can combine small NAL
units into STAP-A and split large ones into FU-A. Use `aggregate: false` to
disable STAP-A. If the parameter is absent or zero, select
`RtpH264PacketizationMode.SingleNalUnit`. Every NAL must then fit in one
packet. An undersized buffer can be retried with more space without consuming
a sequence number.

The same writer accepts `RtpHevcPacketizer`, `RtpVp8Packetizer`,
`RtpVp9Packetizer`, `RtpAv1Packetizer` and `RtpJpegPacketizer`. For an already
prepared payload, use `WritePacket` with the appropriate RTP clock and marker
bit for the negotiated codec.

## Motion JPEG over RTP and RTSP

For [RFC 2435](https://www.rfc-editor.org/rfc/rfc2435.html), use a
`JPEG/90000` track (static RTP/AVP payload type 26). Pass one complete
picture from `MjpegEncoderFactory` or another sequential JPEG encoder.
Reuse the writer across pictures and the datagram buffer across packets.

```csharp
RtpPacketWriter writer = new(26, ssrc, initialSequence);
byte[] datagram = new byte[1200];

void SendJpeg(ReadOnlySpan<byte> jpeg, uint timestamp90k)
{
    RtpJpegPacketizer picture = new(jpeg);
    while (writer.TryWriteVideo(ref picture, timestamp90k, datagram, out int length))
    {
        SendDatagram(datagram.AsSpan(0, length));
    }
}
```

Types 0 and 1 carry 8-bit YCbCr 4:2:2 and 4:2:0 with standard Huffman
coding in one interleaved scan. Leave `OptimizeHuffmanTables` disabled.
Types 64 and 65 also carry a restart interval. The sender includes both
quantization tables in the first packet of each picture (Q=255). It copies
the compressed scan directly. Application metadata, including EXIF rotation
and ICC profiles, does not travel in these payloads. Use separate storage
for the input and output. Discard a failed picture and advance the timestamp
before sending its successor.

The payload signals dimensions in eight-pixel blocks up to 2040 pixels per
axis. To preserve partial blocks, signal the exact `Width` and `Height` of
the packetizer through SDP or `RtpPayloadDescription`. The receiver uses
those dimensions when both match the transmitted block counts.

For ordered RTP use `RtpJpegDepacketizerFactory` with `RtpTrackReceiver`.
For an RTSP camera use `RtspReader`. Register `MjpegDecoderFactory` for
playback. Each intact picture is independently decodable after packet loss.

## HEVC over RTP and RTSP

`RtspReader` accepts `H265/90000` over interleaved TCP and unicast UDP.
Register `HevcDecoderFactory` from `Mediana.Codecs.Hevc` to decode pictures.
Register `HevcStreamMetadataReader` when opening metadata is required.
A track that supplies its parameter sets only in the media stream can be
opened before its dimensions are known.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddVideoDecoder(new HevcDecoderFactory())
    .AddStreamMetadataReader(new HevcStreamMetadataReader())
    .Build();
await using RtspReader camera = await RtspReader.OpenAsync(address, allocator,
    new RtspReaderOptions { Transport = RtspTransport.InterleavedTcp }, cancellationToken);
await using VideoSession video = engine.OpenVideo(camera, allocator, cancellationToken: cancellationToken);
using VideoFrame? picture = await video.ReadFrameAsync(cancellationToken);
```

For ordered RTP datagrams use `RtpHevcDepacketizerFactory` with
`RtpTrackReceiver`. Read the receiver after each push. Each returned
`MediaPacket` owns one complete `StreamFormats.HevcAnnexBAccessUnit` with
a 90 kHz presentation clock. Dispose it when finished. The optional opening
configuration contains Annex B NAL units from the SDP parameters
`sprop-vps`, `sprop-sps`, `sprop-pps` and `sprop-sei`. Parameter sets may
also be transmitted in-band. The decoder needs the referenced SPS and PPS
before the first slice that uses them.

The receiver implements [RFC 7798](https://www.rfc-editor.org/rfc/rfc7798)
single-stream transmission in decoding order (`tx-mode=SRST`,
`sprop-max-don-diff=0`). It handles single NAL units, aggregation packets,
fragmentation units and PACI encapsulation. The marker ends an access unit.
Loss within an access unit discards the damaged picture. Pictures resume
at a base-layer BLA, IDR or CRA picture.

To transmit encoded HEVC, pass one access unit and the width of its NAL
length fields to `RtpHevcPacketizer`. Use zero for Annex B. For MP4 or
Matroska, obtain `LengthSize` from `HevcDecoderConfiguration.Read` and
signal the matching parameter sets in SDP or supply them in-band.

```csharp
RtpHevcPacketizer sender = new(packet.Data, lengthSize);
while (sender.TryWritePayload(payloadBuffer, out int written, out bool marker))
{
    SendRtpPayload(payloadBuffer.AsSpan(0, written), timestamp, marker);
}
```

The sender borrows the packet and writes into the supplied payload buffer.
It aggregates adjacent NAL units that fit unless `aggregate: false` is
specified. Larger units are fragmented. Size the buffer for the payload
after accounting for network and RTP headers. Use the same presentation
timestamp for all payloads of one access unit, increment the sequence number
per datagram and finish reading each payload before the next write.

## VP8 over RTP and RTSP

`RtspReader` accepts SDP tracks declared as `VP8/90000` on interleaved TCP
and unicast UDP. Register `Vp8DecoderFactory` from `Mediana.Codecs.Vp8` with
the engine to decode the track. For an ordered RTP source, pass a
depacketizer from `RtpVp8DepacketizerFactory` to `RtpTrackReceiver`.
Read the receiver after every push and dispose each returned packet.
A complete packet has format `StreamFormats.Vp8` and the frame's 90 kHz timestamp.

The receiver waits for a keyframe at startup and after loss that could affect
reference pictures. A gap inside a known non-reference frame discards that
frame while preserving the previous references. The RTP marker ends a frame.
`RtpVp8PayloadDescriptor.TryParse` exposes partition starts, picture IDs and
temporal-layer information independently of reassembly.

For synchronous processing of already ordered packets from one source,
`RtpVp8FrameAssembler.TryAssemble` takes the number of packets lost since the
previous call. It returns a borrowed span over a complete single-packet
frame or reusable fragment storage. Consume the span before releasing the
input, advancing the assembler or disposing it. Use `RtpTrackReceiver`
when the output must survive those operations or needs an extended clock.

To send an encoded frame, supply a reusable payload buffer sized for the
transport after accounting for RTP and network headers.

```csharp
RtpVp8Packetizer sender = new(codedFrame, pictureId);
while (sender.TryWritePayload(payloadBuffer, out int written, out bool marker))
{
    SendRtpPayload(payloadBuffer[..written], timestamp, marker);
}
```

The sender borrows the frame, writes one RFC 7741 payload per call and
uses partition ID zero throughout. Keep the timestamp fixed for the frame
and advance the RTP sequence number per packet. Consume or copy the
payload before reusing the buffer. The application supplies the RTP header
and transport.

## VP9 over RTP and RTSP

`RtspReader` accepts `VP9/90000` tracks over interleaved TCP or unicast UDP.
Register `Vp9DecoderFactory` to decode profiles 0 through 3. For an ordered
RTP source use `RtpVp9DepacketizerFactory` with `RtpTrackReceiver`. Drain the
receiver after each push and dispose each returned `MediaPacket`.

The receiver produces `StreamFormats.Vp9` packets in a 90 kHz time base.
It uses the coded frame header to resume on a key frame at startup or after
packet loss. For scalable streams the receiver exposes the base spatial layer
with all its temporal layers. The end-of-frame flag can close that layer before
the final RTP marker. `RtpVp9PayloadDescriptor.TryParse` reads flexible and
non-flexible descriptors, including picture IDs and layer indices.

To transmit one access unit from WebM or IVF, keep the coded bytes unchanged
and supply a reusable payload buffer that excludes the RTP header.

```csharp
RtpVp9Packetizer sender = new(packet.Data.Span, pictureId);
while (sender.TryWritePayload(payloadBuffer, out int written, out bool marker))
{
    SendRtpPayload(payloadBuffer[..written], timestamp, marker);
}
pictureId = sender.PictureId;
```

The sender writes single-spatial-layer payloads using the non-flexible
format in [RFC 9628](https://www.rfc-editor.org/rfc/rfc9628). It separates
hidden reference pictures from the final displayed picture in a superframe.
Each picture has its own marker and optional 15-bit ID. All pictures in the
access unit share the timestamp. Advance the RTP sequence for each payload
and consume the bytes before reusing the buffer. The application supplies
the RTP header and transport.

## AV1 over RTP and RTSP

`RtspReader` accepts `AV1/90000` over interleaved TCP and unicast UDP.
Register `Av1DecoderFactory` with the media engine. For ordered RTP packets,
create a receiver with `RtpAv1DepacketizerFactory` and `RtpTrackReceiver`.
It publishes `StreamFormats.Av1InBand` packets with sized OBUs. A marker,
a timestamp change or end of input closes a temporal unit. Drain `Read()`
until it returns null after each push and after `CompleteInput()`. If a
timestamp change closes an unmarked unit, the same push may also complete
the next unit.

Supply one low-overhead temporal unit at a time to the sender. Include the
sequence header in-band at the start of each coded video sequence. A receiver
joining the stream or recovering after loss waits for a sequence header and
a shown key frame. All packets of a temporal unit share its 90 kHz timestamp.

```csharp
RtpAv1Packetizer sender = new(packet.Data.Span);
while (writer.TryWriteVideo(ref sender, timestamp90k, datagram, out int written))
{
    SendDatagram(datagram.AsSpan(0, written));
}
```

The sender omits temporal delimiters, tile lists and in-band OBU sizes from
the RTP payload. It keeps distinct spatial and temporal layer IDs in separate
packets. The receiver supports both explicitly sized and implicit final
elements, including fragmented OBUs, as described in the
[AOMedia AV1 RTP specification](https://aomediacodec.github.io/av1-rtp-spec/).

## Live playback

Use `OpenLivePlayback` for a display that needs the newest available picture.
The session reads one sequential input in the background and feeds the selected
video and audio decoders. It works with an open reader and its allocator, or
with an unused `ContainerSession`. Ownership transfers on successful opening.
A borrowed byte source stays with the caller. Keep the input open until the
session has been disposed.

For example, an RTSP camera carrying H.264 Annex B and G.711 μ-law can feed
a display and a PCM output through the same connection.

```csharp
using Mediana;
using Mediana.Codecs.H264;
using Mediana.Codecs.Pcm;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Audio;
using Mediana.Streaming.Rtsp;

MediaEngine engine = new MediaEngineBuilder()
    .AddVideoDecoder(new H264AnnexBDecoderFactory())
    .AddAudioDecoder(new WaveCompressedAudioCodec(WaveCompressedAudioEncoding.MuLaw))
    .Build();
MediaBufferAllocator allocator = new(bufferBudgetBytes);
await using RtspReader reader = await RtspReader.OpenAsync(address, allocator, cancellationToken: cancellationToken);
await using LivePlaybackSession live = engine.OpenLivePlayback(reader, allocator, new() { EnableAudio = true });

async Task DisplayAsync()
{
    while (await live.ReadLatestAsync(cancellationToken) is VideoFrame frame)
    {
        using (frame) { await displayAsync(frame, cancellationToken); }
    }
}

async Task PlayAsync()
{
    while (await live.ReadAudioAsync(cancellationToken) is AudioFrame block)
    {
        using (block) { await playPcmAsync(block, cancellationToken); }
    }
}

await Task.WhenAll(DisplayAsync(), PlayAsync());
```

For a render loop, poll `TakeLatest()` and `TakeAudio()` and observe
`Completion` for errors and end of input. Both polling methods immediately
return null when no frame is pending. Each track supports one consumer.
The caller owns each returned frame and can keep it past session disposal.
Async reads wait for new data, return null for an absent track or after
drain, and propagate input and decoder failures after pending data.
Cancelling a wait leaves reception running. Dispose the session to stop
reception and release untaken data. The reader must support cancellation.

When there is no render tick, await `ReadLatestAsync` to avoid waking
the client between frames. See the [video display measurements](performance/results/2026-12-15-rtsp-tunnel/README.md#video-display)
for CPU costs and first-frame latency.

When only an audio track is selected, `OpenLivePlayback` reads from the
container as the decoder requests packets. Other tracks still count toward
the input read budget. The [audio measurements](performance/results/2026-12-15-live-start/README.md#audio-only-live-decoding)
cover both single-CPU and two-CPU clients. Video and reconnecting sessions
keep separate packet reception and decoding.

- Video defaults to the first video track. Enable audio explicitly. Set
  `VideoStreamIndex` or `AudioStreamIndex` to select a particular track.
- Only the newest decoded picture is retained. For independent pictures
  (Motion JPEG, DV, ProRes), newer input can also replace a waiting packet
  before decoding. Predictive streams normally decode all packets in order.
  Set `MaxVideoLag` to discard a late predictive sequence and restart at
  a verified random-access unit. The codec must support restart inspection
  and the reader must deliver complete access units. Lag measures time waiting
  for the decoder from packet arrival, excluding network and display time.
- PCM blocks retain their source timestamps. `AudioBufferDuration` bounds
  queued audio by sample count (500 ms by default). The newest block always
  fits. A sample rate change clears the old queue. The application controls
  audio and video presentation timing.
- `Statistics` separates skipped input from decoded frames or audio blocks
  evicted before delivery. Packet and frame read budgets include discarded
  input and untaken output respectively. Use ordinary video and audio sessions
  for processing every frame of a recording.

## Reconnecting live sources

Use `ConnectLivePlayback` with a factory that opens a fresh reader on each
attempt. The engine owns each returned reader. For the RTSP engine above:

```csharp
await using LivePlaybackSession live = engine.ConnectLivePlayback(
    async (memory, token) => await RtspReader.OpenAsync(address, memory, cancellationToken: token),
    allocator,
    new LivePlaybackOptions { EnableAudio = true },
    new LiveReconnectOptions
    {
        ConnectTimeout = TimeSpan.FromSeconds(10),
        ReadTimeout = TimeSpan.FromSeconds(5),
        MaxRetries = 5
    });
```

A Motion JPEG camera can use the same API with `MjpegHttpReader.OpenAsync`
and a registered MJPEG decoder. Pass the supplied allocator and cancellation
token through to the reader. Opening runs in the background. Dispose the
session to interrupt a connection attempt, a pending read or a retry delay.

- `State` changes from `Connecting` to `Playing` on first decoded output.
  During the retry delay it reports `Reconnecting`. `LastError` retains
  the latest failure. `Reconnects` counts successful reader replacements.
  `Completion` reports terminal errors even when using polling.
- Retry delays start at 500 ms and double up to 10 seconds. Decoding a
  picture or PCM block resets the delay and retry count. By default there
  is no retry count limit or connection or packet deadline. Deadlines
  require cooperative cancellation. Packet deadlines exclude decoder work.
- By default temporary transport errors, timeouts and clean end of input
  trigger reconnection. Set `ReconnectOnEnd = false` to drain and finish at
  clean EOF. Authentication errors and missing resources are terminal.
  `ShouldRetry` overrides classification of open and read failures, including
  EOF when reconnection is enabled. Cancellation, track setup, decoder errors
  and read budget exhaustion bypass the retry policy.
- Waiting consumers may continue across attempts. Pending frames from the
  old connection are discarded. Already acquired frames stay valid.
  Statistics and read budgets span all attempts. Track descriptions and
  timestamp origins may change between connections. Playback waits for
  an IDR picture in H.264 or an IRAP picture in HEVC. While waiting at
  startup or after a lag reset, both decoders retain parameter sets
  received in earlier access units of the same connection.

### Reusing buffers between threads

When the decoder and display run on different threads, a dedicated
`System.Buffers.ArrayPool<byte>` can reuse frame storage across handoffs.
Pass `MediaBufferAllocator.FromArrayPool(bufferBudgetBytes, pool)` for
the entire session. Choose the largest pooled array and arrays per size
bucket with `ArrayPool<byte>.Create(maxArrayLength, maxArraysPerBucket)`.
The allocator counts full outstanding rentals, including frames held by the
display. Idle arrays retained by the pool are outside that budget.
