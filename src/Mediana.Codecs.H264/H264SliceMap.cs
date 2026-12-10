// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    internal class H264SliceMap(WritableMediaBuffer storage, int[] macroblockCounts) : IDisposable
    {
        public ReadOnlySpan<int> Owners => MemoryMarshal.Cast<byte, int>(storage.Span);
        public int MacroblockCount(int slice) => macroblockCounts[slice];

        public static bool IsRequired(IReadOnlyList<H264SliceRegion> slices) =>
            slices[0].Header.Picture.SliceGroups is not null || (slices[0].Header.Sequence.AllowsArbitrarySliceOrder &&
            (slices[0].Header.FirstMacroblock != 0 || slices.Any(slice => slice.EndMacroblock <= slice.Header.FirstMacroblock)));

        public static H264SliceMap Create(IReadOnlyList<H264SliceRegion> slices, MediaBufferAllocator allocator, CancellationToken token)
        {
            H264SliceHeader first = slices[0].Header;
            H264SequenceParameterSet sequence = first.Sequence;
            H264PictureLayout layout = first.Layout;
            int count = layout.MacroblockCount;
            if (slices.Count > count)
            {
                throw new InvalidDataException("The H.264 picture has more slices than macroblocks.");
            }
            WritableMediaBuffer storage = allocator.Allocate(checked(count * sizeof(int)));
            bool complete = false;
            try
            {
                H264SliceGroups? groups = first.Picture.SliceGroups;
                int units = checked(sequence.WidthInMbs * sequence.HeightInMapUnits);
                using WritableMediaBuffer? groupStorage = groups is null ? null : allocator.Allocate(units);
                ReadOnlySpan<byte> groupMap = [];
                if (groups is not null && groupStorage is not null)
                {
                    groups.WriteMap(groupStorage.Span, sequence.WidthInMbs, sequence.HeightInMapUnits, first.SliceGroupChangeCycle);
                    groupMap = groupStorage.Span;
                }
                Span<int> owners = MemoryMarshal.Cast<byte, int>(storage.Span);
                owners.Fill(-1);
                for (int index = 0; index < slices.Count; index++)
                {
                    ref int entry = ref owners[slices[index].Header.FirstMacroblock];
                    if (entry >= 0)
                    {
                        throw new InvalidDataException("Two H.264 slices start at the same macroblock.");
                    }
                    entry = index;
                }
                Span<int> latest = stackalloc int[8];
                latest.Fill(-1);
                int[] counts = new int[slices.Count];
                for (int address = 0; address < count; address++)
                {
                    if ((address & 255) == 0)
                    {
                        token.ThrowIfCancellationRequested();
                    }
                    int unit = MapUnit(address, sequence, layout);
                    int group = groupMap.IsEmpty ? 0 : groupMap[unit];
                    int start = owners[address];
                    if (start >= 0)
                    {
                        latest[group] = start;
                    }
                    int owner = latest[group];
                    if (owner < 0)
                    {
                        throw new InvalidDataException("The H.264 slice group has no slice covering its first macroblock.");
                    }
                    owners[address] = owner;
                    counts[owner]++;
                }
                H264SliceMap map = new(storage, counts);
                complete = true;
                return map;
            }
            finally
            {
                if (!complete)
                {
                    storage.Dispose();
                }
            }
        }

        private static int MapUnit(int address, H264SequenceParameterSet sequence, H264PictureLayout layout)
        {
            if (sequence.FrameMbsOnly || layout.IsField)
            {
                return address;
            }
            if (layout.MacroblockAdaptiveFrameField)
            {
                return address / 2;
            }
            int columns = sequence.WidthInMbs;
            return address / (2 * columns) * columns + address % columns;
        }

        public void Dispose() => storage.Dispose();
    }
}
