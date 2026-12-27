// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Streaming.Rtsp
{
    public partial class RtspReader
    {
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
            if (await TryHandleControlRecordAsync(record, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
            if (interleaved[record.Channel] is RtspTrack track)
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
                if (await TryHandleControlRecordAsync(received, cancellationToken).ConfigureAwait(false))
                {
                    return true;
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

        private async ValueTask<bool> TryHandleControlRecordAsync(RtspRecord record, CancellationToken cancellationToken)
        {
            if (record.Response is not RtspMessage response)
            {
                return false;
            }
            await controller.HandleResponseAsync(response, cancellationToken).ConfigureAwait(false);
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
    }
}
