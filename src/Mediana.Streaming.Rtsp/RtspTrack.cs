// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspTrack(Uri address, RtpTrackReceiver receiver, int clockRate, string profile,
        string? mikeyOffer, RtspUdpFeedback? feedback, RtspTransportFeedback? transportFeedback) : IDisposable
    {
        private readonly RtspReception reception = new(clockRate);
        private volatile bool ended;
        private RtspUdpPair? sockets;
        private RtpReorderBuffer? reorder;
        private RtspUdpInput? media;
        private RtspUdpInput? control;
        private SrtpReceiver? inbound;
        private SrtpSender? outbound;
        public string Profile { get; } = profile;
        public Uri Address { get; } = address;
        public RtpTrackReceiver Receiver { get; } = receiver;
        public int MediaChannel { get; private set; } = -1;
        public int ControlChannel { get; private set; } = -1;
        public bool Ended => ended;
        public RtspReceptionInfo? Reception => Receiver.TimestampOrigin is uint origin ? reception.Snapshot(origin) : null;

        public string OpenSockets(IPAddress localAddress, CancellationToken cancellationToken)
        {
            sockets = RtspUdpPair.Bind(localAddress, cancellationToken);
            return FormattableString.Invariant($"{Profile};unicast;client_port={sockets.MediaPort}-{sockets.ControlPort}");
        }

        public string PrepareKeys()
        {
            if (!Profile.Equals("RTP/SAVP", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
            if (Address.Scheme != "rtsps")
            {
                throw new NotSupportedException("RTSP direct key exchange requires TLS.");
            }
            return RtspMikey.CreateRequest(reception.GetReceiverId(), Address, out outbound);
        }

        public void SetInterleaved(RtspTransportParameters transport, string? keyManagement)
        {
            if (!transport.Profile.Equals(Profile + "/TCP", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The RTSP server did not select interleaved TCP.");
            }
            (MediaChannel, ControlChannel) = transport.ReadPair("interleaved", 0, byte.MaxValue);
            if (outbound is not null)
            {
                inbound = RtspMikey.ReadResponse(Address, keyManagement, mikeyOffer);
                mikeyOffer = null;
            }
        }

        public bool TryUnprotect(bool isControl, ref Memory<byte> data)
        {
            if (inbound is null)
            {
                return true;
            }
            int length;
            bool accepted = isControl
                ? inbound.TryUnprotectRtcp(data.Span, out length)
                : inbound.TryUnprotectRtp(data.Span, out length);
            data = data[..length];
            return accepted;
        }

        public async ValueTask SetUdpAsync(RtspTransportParameters transport, IPAddress remote, MediaBufferAllocator allocator,
            TimeSpan reorderDelay, CancellationToken cancellationToken)
        {
            if (!transport.Profile.Equals(Profile, StringComparison.OrdinalIgnoreCase) &&
                !transport.Profile.Equals(Profile + "/UDP", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The RTSP server did not select unicast UDP.");
            }
            RtspUdpPair pair = sockets ?? throw new InvalidOperationException("RTSP client ports are unavailable.");
            (int rtp, int rtcp) = transport.ReadPair("server_port", 1, ushort.MaxValue);
            if (transport.Get("client_port") is not null &&
                transport.ReadPair("client_port", 1, ushort.MaxValue) != (pair.MediaPort, pair.ControlPort))
            {
                throw new InvalidDataException("The RTSP server changed the requested client ports.");
            }
            if (transport.Get("source") is string source &&
                (!IPAddress.TryParse(source, out IPAddress? sourceAddress) || !RtspConnection.NormalizeAddress(sourceAddress).Equals(remote)))
            {
                throw new NotSupportedException("The RTSP server advertises a separate RTP source address.");
            }
            await pair.ConnectAsync(remote, rtp, rtcp, cancellationToken).ConfigureAwait(false);
            media = new(pair.Media, this, false, allocator);
            control = new(pair.Control, this, true, allocator);
            reorder = new(Receiver, reorderDelay, allocator);
        }

        public IEnumerable<RtspUdpInput> GetUdpInputs()
        {
            if (media is not null && control is not null)
            {
                yield return media;
                yield return control;
            }
        }

        public bool Push(ReadOnlyMemory<byte> data)
        {
            if (Ended || !RtpPacket.TryParse(data, out RtpPacket packet))
            {
                return false;
            }
            if (!Receiver.Accepts(packet))
            {
                if (reorder is null || feedback is null ||
                    !feedback.TryRestore(packet, reorder, out RtpPacket original))
                {
                    return false;
                }
                reception.RecordPacket(packet, retransmission: true);
                transportFeedback?.Observe(packet, reception, original.SynchronizationSource);
                return reorder.Push(original);
            }
            if (reorder?.SynchronizationSource is uint expected && expected != packet.SynchronizationSource)
            {
                return false;
            }
            reception.RecordPacket(packet);
            transportFeedback?.Observe(packet, reception, packet.SynchronizationSource);
            return reorder?.Push(packet) ?? Receiver.Push(packet);
        }

        public ValueTask SendTransportFeedbackAsync(ReadOnlyMemory<byte> name, CancellationToken cancellationToken) =>
            !Ended && transportFeedback is not null && sockets is not null
                ? transportFeedback.SendDueAsync(sockets.Control, name, cancellationToken)
                : ValueTask.CompletedTask;

        public async ValueTask<TimeSpan?> NextUdpEventAsync(ReadOnlyMemory<byte> name, CancellationToken cancellationToken)
        {
            if (Ended || reorder is null)
            {
                return default;
            }
            await SendTransportFeedbackAsync(name, cancellationToken).ConfigureAwait(false);
            TimeSpan? remaining = reorder.TimeUntilReady();
            if (remaining is TimeSpan wait && wait > TimeSpan.Zero && feedback is not null &&
                sockets is not null && reception.CanSendEarly)
            {
                remaining = await feedback.RequestAsync(reorder, wait, sockets.Control, reception, name, cancellationToken)
                    .ConfigureAwait(false);
            }
            if (transportFeedback?.TimeUntilDue is TimeSpan due && (remaining is null || due < remaining))
            {
                return due;
            }
            return remaining;
        }

        public bool TryReleasePacket() => !Ended && reorder?.TryRelease() == true;

        public MediaPacket? Read() => Ended && reorder is not null ? reorder.ReadRemaining() : Receiver.Read();

        public void ReadControl(ReadOnlySpan<byte> data)
        {
            if (!Ended && reception.ReadControl(data))
            {
                EndInput();
            }
        }

        public async ValueTask SendReportAsync(RtspConnection connection, ReadOnlyMemory<byte> name, Memory<byte> buffer,
            CancellationToken cancellationToken)
        {
            if (Ended)
            {
                return;
            }
            int length = reception.WriteReport(name.Span, buffer.Span[4..]);
            if (length == 0 || Ended)
            {
                return;
            }
            if (sockets is not null)
            {
                await sockets.Control.SendAsync(buffer.Slice(4, length), SocketFlags.None, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                if (outbound is not null)
                {
                    length = outbound.ProtectRtcp(buffer.Span[4..], length);
                }
                await connection.SendInterleavedAsync((byte)ControlChannel, buffer[..(4 + length)], cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        public void EndInput()
        {
            if (!Ended)
            {
                ended = true;
                if (reorder is null)
                {
                    Receiver.CompleteInput();
                }
            }
        }

        public void Dispose()
        {
            inbound?.Dispose();
            outbound?.Dispose();
            sockets?.Dispose();
            media?.Dispose();
            control?.Dispose();
            transportFeedback?.Dispose();
            reorder?.Dispose();
            Receiver.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
