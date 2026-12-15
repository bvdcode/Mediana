// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtsp
{
    /// <summary>Reads live RTSP/1.0 tracks as ordinary Mediana packets. Owns the connections it opens.</summary>
    public class RtspReader : IContainerReader
    {
        private readonly RtspConnection connection;
        private readonly RtspTrack[] tracks;
        private readonly RtspTrack?[] interleaved = new RtspTrack?[256];
        private readonly RtspUdpInput[] udpInputs;
        private readonly Task[] udpWaits;
        private readonly CancellationTokenSource lifetime = new();
        private readonly SemaphoreSlim readGate = new(1);
        private readonly RtspControlLoop controller;
        private readonly Task controlLoop;
        private readonly byte[] canonicalName;
        private Task<RtspRecord?>? udpControl;
        private RtspTrack? pending;
        private int disposed;
        private int endedTracks;
        private int drainTrack;
        private int nextUdpInput;

        private RtspReader(RtspConnection connection, List<RtspTrack> tracks, Uri playAddress, RtspSessionIdentity session,
            bool sendReceiverReports)
        {
            this.connection = connection;
            this.tracks = tracks.ToArray();
            foreach (RtspTrack track in tracks)
            {
                if (track.MediaChannel >= 0)
                {
                    RegisterChannel(track.MediaChannel, track);
                    RegisterChannel(track.ControlChannel, track);
                }
            }
            udpInputs = tracks.SelectMany(static track => track.GetUdpInputs()).ToArray();
            udpWaits = new Task[udpInputs.Length + 1];
            Streams = Array.AsReadOnly(tracks.Select(static track => track.Receiver.Stream).ToArray());
            canonicalName = sendReceiverReports ? RtspControlLoop.CreateCanonicalName() : [];
            controller = new(connection, playAddress, session, sendReceiverReports ? this.tracks : [], canonicalName);
            controlLoop = controller.RunAsync(lifetime.Token);
        }

        public ContainerInfo Info { get; } = new("rtsp");
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }

        /// <summary>Gets a track snapshot without interrupting reception or closing the reporting interval.
        /// Returns null until the selected stream has an RTP time origin and has received media.</summary>
        public RtspReceptionInfo? GetReceptionInfo(int streamIndex)
        {
            foreach (RtspTrack track in tracks)
            {
                if (track.Receiver.Stream.StreamIndex == streamIndex)
                {
                    return track.Reception;
                }
            }
            throw new ArgumentOutOfRangeException(nameof(streamIndex));
        }

        public static async ValueTask<RtspReader> OpenAsync(Uri address, MediaBufferAllocator allocator,
            RtspReaderOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(address);
            ArgumentNullException.ThrowIfNull(allocator);
            RtspPresentation.ValidateAddress(address);
            options ??= new();
            ArgumentOutOfRangeException.ThrowIfLessThan(options.TrackIndex.GetValueOrDefault(), 0);
            if (!Enum.IsDefined(options.Transport))
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }
            ArgumentNullException.ThrowIfNull(options.Depacketizers);
            if (options.UdpNackDelay < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "The UDP NACK delay cannot be negative.");
            }
            if (options.UdpReorderDelay < TimeSpan.Zero || options.UdpReorderDelay.TotalMilliseconds > uint.MaxValue - 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }
            RtspConnection connection = await RtspConnection.ConnectAsync(address, allocator, options, cancellationToken)
                .ConfigureAwait(false);
            List<RtspTrack> tracks = [];
            bool transferred = false;
            try
            {
                RtspMessage response = await connection.ExchangeAsync("DESCRIBE", address, "Accept: application/sdp\r\n", cancellationToken)
                    .ConfigureAwait(false);
                RtspSdp sdp = RtspSdp.Parse(response.Body.Span);
                Uri basis = RtspPresentation.Resolve(address, response.Get("Content-Base") ?? response.Get("Content-Location"), address);
                RtspPresentation.AddTracks(tracks, sdp, basis, address, options, allocator);
                Uri playAddress = sdp.Control is null && tracks.Count == 1 ? tracks[0].Address :
                    RtspPresentation.Resolve(basis, sdp.Control, address);
                RtspSessionIdentity session = await SetUpAsync(connection, tracks, options, allocator, cancellationToken)
                    .ConfigureAwait(false);
                RtspMessage play = await connection.ExchangeAsync("PLAY", playAddress, session.Header, cancellationToken).ConfigureAwait(false);
                RtspPresentation.ReadOrigins(play.Get("RTP-Info"), basis, address, tracks);
                RtspReader reader = new(connection, tracks, playAddress, session, options.SendReceiverReports);
                transferred = true;
                return reader;
            }
            finally
            {
                if (!transferred)
                {
                    foreach (RtspTrack track in tracks)
                    {
                        track.Dispose();
                    }
                    await connection.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private static async ValueTask<RtspSessionIdentity> SetUpAsync(RtspConnection connection, List<RtspTrack> tracks,
            RtspReaderOptions options, MediaBufferAllocator allocator, CancellationToken cancellationToken)
        {
            RtspSessionIdentity session = RtspSessionIdentity.Parse(null);
            int index = 0;
            foreach (RtspTrack track in tracks)
            {
                string offer;
                if (options.Transport == RtspTransport.InterleavedTcp)
                {
                    int channel = index * 2;
                    if (channel >= byte.MaxValue)
                    {
                        throw new NotSupportedException("The RTSP presentation requires more than the available interleaved channels.");
                    }
                    offer = FormattableString.Invariant($"{track.Profile}/TCP;unicast;interleaved={channel}-{channel + 1}");
                }
                else
                {
                    offer = track.OpenSockets(connection.LocalAddress, cancellationToken);
                }
                string keys = track.PrepareKeys();
                RtspMessage response = await connection.ExchangeAsync("SETUP", track.Address,
                    session.Header + keys + "Transport: " + offer + "\r\n", cancellationToken).ConfigureAwait(false);
                if (response.Get("Session") is string sessionHeader)
                {
                    RtspSessionIdentity negotiated = RtspSessionIdentity.Parse(sessionHeader);
                    if (session.Id is not null && session.Id != negotiated.Id)
                    {
                        throw new InvalidDataException("The RTSP server changed the session identity during SETUP.");
                    }
                    session = negotiated;
                }
                RtspTransportParameters selected = new(response.Get("Transport")
                    ?? throw new InvalidDataException("The RTSP SETUP reply has no transport."));
                if (options.Transport == RtspTransport.InterleavedTcp)
                {
                    track.SetInterleaved(selected, response.Get("KeyMgmt"));
                }
                else
                {
                    await track.SetUdpAsync(selected, connection.RemoteAddress, allocator, options.UdpReorderDelay, cancellationToken)
                        .ConfigureAwait(false);
                }
                index++;
            }
            return session;
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            if (!await readGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("RTSP packet reads must not overlap.");
            }

            try
            {
                using CancellationTokenSource? linked = cancellationToken.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token) : null;
                CancellationToken token = linked?.Token ?? lifetime.Token;
                token.ThrowIfCancellationRequested();
                while (true)
                {
                    if (pending?.Read() is MediaPacket ready)
                    {
                        return ready;
                    }
                    pending = null;
                    if (endedTracks == tracks.Length)
                    {
                        return ReadCompletedTrack();
                    }

                    bool received = udpInputs.Length == 0
                        ? await ReadInterleavedAsync(token).ConfigureAwait(false)
                        : await ReadUdpAsync(token).ConfigureAwait(false);
                    if (!received)
                    {
                        foreach (RtspTrack track in tracks)
                        {
                            track.EndInput();
                        }
                        endedTracks = tracks.Length;
                    }
                }
            }
            finally
            {
                readGate.Release();
            }
        }

        private MediaPacket? ReadCompletedTrack()
        {
            while (drainTrack < tracks.Length)
            {
                if (tracks[drainTrack].Read() is MediaPacket packet)
                {
                    return packet;
                }
                drainTrack++;
            }
            return null;
        }

        private async ValueTask<bool> ReadInterleavedAsync(CancellationToken cancellationToken)
        {
            RtspRecord? next = await connection.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (next is not RtspRecord record)
            {
                return false;
            }
            if (record.Response is RtspMessage response)
            {
                await controller.HandleResponseAsync(response, cancellationToken).ConfigureAwait(false);
            }
            else if (interleaved[record.Channel] is RtspTrack track)
            {
                bool control = record.Channel == track.ControlChannel;
                Memory<byte> payload = record.Payload;
                if (track.TryUnprotect(control, ref payload))
                {
                    Accept(track, control, payload);
                }
            }
            return true;
        }

        private async ValueTask<bool> ReadUdpAsync(CancellationToken cancellationToken)
        {
            TimeSpan? wait = null;
            foreach (RtspTrack track in tracks)
            {
                if (track.TryReleasePacket())
                {
                    pending = track;
                    return true;
                }
                TimeSpan? next = await track.NextUdpEventAsync(canonicalName, cancellationToken).ConfigureAwait(false);
                if (next is TimeSpan delay && (wait is null || delay < wait))
                {
                    wait = delay;
                }
            }
            udpControl ??= connection.ReadAsync(lifetime.Token).AsTask();
            udpWaits[0] = udpControl;
            for (int i = 0; i < udpInputs.Length; i++)
            {
                int index = (nextUdpInput + i) % udpInputs.Length;
                udpWaits[i + 1] = udpInputs[index].ReceiveAsync(lifetime.Token);
            }

            Task completed;
            try
            {
                completed = await Task.WhenAny(udpWaits).WaitAsync(wait ?? Timeout.InfiniteTimeSpan, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException) when (wait is not null)
            {
                return true;
            }
            if (ReferenceEquals(completed, udpControl))
            {
                RtspRecord? record = await udpControl.ConfigureAwait(false);
                udpControl = null;
                if (record is not RtspRecord received)
                {
                    return false;
                }
                if (received.Response is RtspMessage response)
                {
                    await controller.HandleResponseAsync(response, cancellationToken).ConfigureAwait(false);
                }
                return true;
            }

            int offset = Array.IndexOf(udpWaits, completed) - 1;
            int receivedIndex = (nextUdpInput + offset) % udpInputs.Length;
            nextUdpInput = (receivedIndex + 1) % udpInputs.Length;
            RtspUdpInput input = udpInputs[receivedIndex];
            int bytes = await ((Task<int>)completed).ConfigureAwait(false);
            Accept(input.Track, input.IsControl, input.Take(bytes));
            await input.Track.SendTransportFeedbackAsync(canonicalName, cancellationToken).ConfigureAwait(false);
            return true;
        }

        private void Accept(RtspTrack track, bool control, ReadOnlyMemory<byte> payload)
        {
            if (control)
            {
                bool wasEnded = track.Ended;
                track.ReadControl(payload.Span);
                if (!wasEnded && track.Ended)
                {
                    endedTracks++;
                    pending = track;
                }
            }
            else if (track.Push(payload))
            {
                pending = track;
            }
        }

        private void RegisterChannel(int channel, RtspTrack track)
        {
            if (interleaved[channel] is not null)
            {
                throw new InvalidDataException("The RTSP server assigned an interleaved channel twice.");
            }
            interleaved[channel] = track;
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
            {
                return;
            }
            await lifetime.CancelAsync().ConfigureAwait(false);
            await readGate.WaitAsync().ConfigureAwait(false);
            try
            {
                await controlLoop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                controller.Dispose();
                if (udpControl is not null)
                {
                    await ((Task)udpControl).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }
                foreach (RtspUdpInput input in udpInputs)
                {
                    await input.WaitForReceiveAsync().ConfigureAwait(false);
                }
                foreach (RtspTrack track in tracks)
                {
                    track.Dispose();
                }
                lifetime.Dispose();
                await connection.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                readGate.Release();
            }
            GC.SuppressFinalize(this);
        }
    }
}
