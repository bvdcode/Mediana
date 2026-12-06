// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Video;

namespace Mediana.Containers.Av1
{
    internal static class Av1AnnexBFraming
    {
        internal static bool HasOpeningSequence(ReadOnlySpan<byte> prefix)
        {
            if (!Av1ObuFraming.TryReadLength(ref prefix, out int temporalBytes) || temporalBytes == 0)
            {
                return false;
            }
            prefix = prefix[..Math.Min(prefix.Length, temporalBytes)];
            int before = prefix.Length;
            if (!Av1ObuFraming.TryReadLength(ref prefix, out int frameBytes) || frameBytes > temporalBytes - (before - prefix.Length))
            {
                return false;
            }
            ReadOnlySpan<byte> frame = prefix[..Math.Min(prefix.Length, frameBytes)];
            if (!TryTakeObu(ref frame, out ReadOnlySpan<byte> delimiter) || !IsDelimiter(delimiter))
            {
                return false;
            }
            while (TryTakeObu(ref frame, out ReadOnlySpan<byte> obu))
            {
                int type = (obu[0] >> 3) & 15;
                if (type == 1) { return HasSequencePayload(obu); }
                if (type is 2 or 3 or 4 or 6 or 7 or 8) { return false; }
            }
            return false;
        }

        internal static int Normalize(Span<byte> temporalUnit, bool allowRecovery, CancellationToken cancellationToken, out int firstPacketBytes)
        {
            ReadOnlySpan<byte> frames = temporalUnit;
            int written = 0;
            firstPacketBytes = 0;
            while (!frames.IsEmpty)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> frame = TakeUnit(ref frames, "frame unit");
                bool frameStart = true;
                while (!frame.IsEmpty)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ReadOnlySpan<byte> obu = TakeUnit(ref frame, "OBU");
                    Av1ObuReader reader = new(obu, allowImplicitFinalSize: true);
                    _ = reader.TryRead(out int type, out ReadOnlySpan<byte> payload);
                    if (reader.ByteOffset != obu.Length)
                    {
                        throw new InvalidDataException("The AV1 Annex B OBU length disagrees with its payload size.");
                    }
                    if (written == 0 && type != 2)
                    {
                        throw new InvalidDataException("An AV1 Annex B temporal unit must start with a temporal delimiter.");
                    }
                    if (written != 0 && type == 2)
                    {
                        ReadOnlySpan<byte> following = frame;
                        if (!allowRecovery || !frameStart || !TryTakeObu(ref following, out ReadOnlySpan<byte> sequence) || !HasSequencePayload(sequence))
                        {
                            throw new InvalidDataException("The AV1 Annex B temporal delimiter placement is invalid.");
                        }
                        if (firstPacketBytes == 0) { firstPacketBytes = written; }
                    }
                    frameStart = false;
                    written += WriteSizedObu(obu, payload, temporalUnit[written..]);
                }
            }
            return written;
        }

        internal static int FindNextPacket(ReadOnlySpan<byte> normalized, CancellationToken cancellationToken)
        {
            Av1ObuReader reader = new(normalized);
            int start = 0;
            while (reader.TryRead(out int type, out _))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (start != 0 && type == 2) { return start; }
                start = reader.ByteOffset;
            }
            return start;
        }

        private static ReadOnlySpan<byte> TakeUnit(ref ReadOnlySpan<byte> input, string unit)
        {
            if (!TryTakeObu(ref input, out ReadOnlySpan<byte> bytes))
            {
                throw new InvalidDataException($"An AV1 Annex B {unit} has an invalid extent.");
            }
            return bytes;
        }

        private static bool TryTakeObu(ref ReadOnlySpan<byte> input, out ReadOnlySpan<byte> obu)
        {
            obu = default;
            if (!Av1ObuFraming.TryReadLength(ref input, out int length) || length == 0 || length > input.Length)
            {
                return false;
            }
            obu = input[..length];
            input = input[length..];
            return true;
        }

        private static bool IsDelimiter(ReadOnlySpan<byte> obu) =>
            TryReadObuPayload(obu, 2, out ReadOnlySpan<byte> payload) && payload.IsEmpty;

        private static bool HasSequencePayload(ReadOnlySpan<byte> obu) =>
            TryReadObuPayload(obu, 1, out ReadOnlySpan<byte> payload) && !payload.IsEmpty && payload[0] >> 5 <= 2;

        private static bool TryReadObuPayload(ReadOnlySpan<byte> obu, int type, out ReadOnlySpan<byte> payload)
        {
            payload = default;
            if ((obu[0] & 0xF9) != type << 3) { return false; }
            int headerBytes = (obu[0] & 4) == 0 ? 1 : 2;
            if (obu.Length < headerBytes || headerBytes == 2 && (obu[1] & 7) != 0) { return false; }
            payload = obu[headerBytes..];
            return (obu[0] & 2) == 0 || (Av1ObuFraming.TryReadLength(ref payload, out int length) && length == payload.Length);
        }

        private static int WriteSizedObu(ReadOnlySpan<byte> obu, ReadOnlySpan<byte> payload, Span<byte> destination)
        {
            byte header = obu[0];
            if ((header & 2) != 0)
            {
                obu.CopyTo(destination);
                return obu.Length;
            }
            int headerBytes = (header & 4) == 0 ? 1 : 2;
            byte extension = headerBytes == 2 ? obu[1] : (byte)0;
            Span<byte> length = stackalloc byte[5];
            int size = payload.Length;
            int lengthBytes = 0;
            do
            {
                byte part = (byte)(size & 127);
                size >>= 7;
                length[lengthBytes++] = size == 0 ? part : (byte)(part | 128);
            }
            while (size != 0);
            int prefixBytes = headerBytes + lengthBytes;
            // Move the payload before writing the header because input and output overlap.
            payload.CopyTo(destination[prefixBytes..]);
            destination[0] = (byte)(header | 2);
            if (headerBytes == 2) { destination[1] = extension; }
            length[..lengthBytes].CopyTo(destination[headerBytes..]);
            return prefixBytes + payload.Length;
        }
    }
}
