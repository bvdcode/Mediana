// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    internal static class RtspPresentation
    {
        private static readonly IRtpDepacketizerFactory[] builtInDepacketizers =
            [
                new RtpAudioDepacketizerFactory(), new RtpAacDepacketizerFactory(),
                new RtpH264DepacketizerFactory(), new RtpHevcDepacketizerFactory(),
                new RtpJpegDepacketizerFactory(), new RtpVp8DepacketizerFactory(), new RtpVp9DepacketizerFactory(),
                new RtpAv1DepacketizerFactory()
            ];

        public static void ValidateAddress(Uri address)
        {
            if (!address.IsAbsoluteUri || address.Scheme is not ("rtsp" or "rtsps") ||
                address.Host.Length == 0 || address.UserInfo.Length != 0 || address.Fragment.Length != 0)
            {
                throw new ArgumentException("An absolute rtsp or rtsps URL without credentials or a fragment is required.", nameof(address));
            }
        }

        public static Uri Resolve(Uri basis, string? reference, Uri server)
        {
            Uri target = reference is null or "*" or "" ? basis : new Uri(basis, reference);
            ValidateAddress(target);
            if (target.Scheme != server.Scheme || !target.IdnHost.Equals(server.IdnHost, StringComparison.OrdinalIgnoreCase) ||
                RtspConnection.GetPort(target) != RtspConnection.GetPort(server))
            {
                throw new NotSupportedException("RTSP control URLs must use the connected server.");
            }
            return target;
        }

        public static void AddTracks(List<RtspTrack> tracks, RtspSdp description, Uri basis, Uri server, RtspReaderOptions options,
            MediaBufferAllocator allocator)
        {
            foreach (RtspSdpMedia track in description.Media)
            {
                if (options.TrackIndex is int selected && selected != track.Index)
                {
                    continue;
                }
                foreach (RtpPayloadDescription payload in track.GetMappings())
                {
                    if (payload.Encoding.Equals("rtx", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    IRtpDepacketizer? depacketizer = CreateDepacketizer(options.Depacketizers, payload, track.Index, allocator)
                        ?? CreateDepacketizer(builtInDepacketizers, payload, track.Index, allocator);
                    if (depacketizer is null)
                    {
                        continue;
                    }
                    bool added = false;
                    try
                    {
                        Uri uri = Resolve(basis, track.Control, server);
                        tracks.Add(new(uri, new RtpTrackReceiver(payload.PayloadType, depacketizer), payload.ClockRate,
                            track.Profile, track.MikeyOffer, track.CreateFeedback(payload, options),
                            track.CreateTransportFeedback(payload.PayloadType, options, allocator)));
                        added = true;
                    }
                    finally
                    {
                        if (!added)
                        {
                            depacketizer.Dispose();
                        }
                    }
                    break;
                }
            }
            if (tracks.Count == 0)
            {
                throw new NotSupportedException("The RTSP description contains no supported selected RTP track.");
            }
        }

        public static void ReadOrigins(string? header, Uri basis, Uri server, List<RtspTrack> tracks)
        {
            if (header is null)
            {
                return;
            }
            foreach (string origin in header.Split(',', StringSplitOptions.TrimEntries))
            {
                Uri? address = null;
                uint? timestamp = null;
                ushort? sequence = null;
                foreach (string parameter in origin.Split(';', StringSplitOptions.TrimEntries))
                {
                    int equals = parameter.IndexOf('=');
                    if (equals <= 0)
                    {
                        continue;
                    }
                    string value = parameter[(equals + 1)..];
                    switch (parameter[..equals].ToLowerInvariant())
                    {
                        case "url":
                            address = Resolve(basis, value, server);
                            break;
                        case "seq" when ushort.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ushort number):
                            sequence = number;
                            break;
                        case "rtptime" when uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out uint ticks):
                            timestamp = ticks;
                            break;
                    }
                }
                RtspTrack? track = address is null && tracks.Count == 1 ? tracks[0] :
                    tracks.Find(candidate => candidate.Address == address);
                if (timestamp is uint first)
                {
                    track?.Receiver.SetOrigin(first, sequence);
                }
                else if (sequence is ushort firstSequence)
                {
                    track?.Receiver.SetInitialSequence(firstSequence);
                }
            }
        }

        private static IRtpDepacketizer? CreateDepacketizer(IReadOnlyList<IRtpDepacketizerFactory> factories,
            RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            foreach (IRtpDepacketizerFactory factory in factories)
            {
                IRtpDepacketizer? depacketizer = factory.Create(payload, streamIndex, allocator);
                if (depacketizer is not null)
                {
                    return depacketizer;
                }
            }
            return null;
        }
    }
}
