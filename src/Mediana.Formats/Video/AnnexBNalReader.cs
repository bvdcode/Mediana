// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;

namespace Mediana.Formats.Video
{
    internal static class AnnexBNalReader
    {
        public static ReadOnlySpan<byte> StartCode => [0, 0, 1];

        public static bool StartsWithAnnexB(ReadOnlySpan<byte> data)
        {
            int start = data.IndexOf(StartCode);
            return start >= 0 && data[..start].IndexOfAnyExcept((byte)0) < 0;
        }

        public static OperationStatus Read(ReadOnlySpan<byte> data, ref int offset, bool complete, out Range unit)
        {
            unit = default;
            ReadOnlySpan<byte> remaining = data[offset..];
            int prefix = remaining.IndexOf(StartCode);
            if (prefix < 0)
            {
                return !complete && remaining.IndexOfAnyExcept((byte)0) < 0
                    ? OperationStatus.NeedMoreData : OperationStatus.InvalidData;
            }
            if (remaining[..prefix].IndexOfAnyExcept((byte)0) >= 0)
            {
                return OperationStatus.InvalidData;
            }

            int start = offset + prefix + StartCode.Length;
            int next = data[start..].IndexOf(StartCode);
            if (next < 0 && !complete)
            {
                return OperationStatus.NeedMoreData;
            }
            int end = next < 0 ? data.Length : start + next;
            int length = data[start..end].TrimEnd((byte)0).Length;
            if (length == 0)
            {
                return OperationStatus.InvalidData;
            }
            unit = start..(start + length);
            offset = end;
            return OperationStatus.Done;
        }
    }
}
