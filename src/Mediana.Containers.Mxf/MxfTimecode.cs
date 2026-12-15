// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Metadata;

namespace Mediana.Containers.Mxf
{
    internal static class MxfTimecode
    {
        internal static MediaTag? Read(MxfLocalSet component)
        {
            if (!component.Has(0x1501) || !component.Has(0x1502)) { return null; }
            long start = component.Int64(0x1501);
            int rate = BinaryPrimitives.ReadUInt16BigEndian(component.Get(0x1502, 2));
            bool drop = component.Has(0x1503) && component.Get(0x1503, 1)[0] == 1;
            if (start < 0 || rate == 0 || drop && rate % 30 != 0) { return null; }

            int omitted = drop ? rate / 15 : 0;
            int minute = 60 * rate - omitted;
            int tenMinutes = 10 * minute + omitted;
            long frames = start % (144L * tenMinutes);
            long droppedMinutes = 9 * (frames / tenMinutes) + Math.Max(0, frames % tenMinutes - omitted) / minute;
            frames += omitted * droppedMinutes;
            long seconds = frames / rate;
            char separator = drop ? ';' : ':';
            string display = FormattableString.Invariant(
                $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}{separator}{frames % rate:00}");
            return new("mxf", "timecode", display);
        }
    }
}
