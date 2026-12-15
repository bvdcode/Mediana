// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mxf
{
    internal class MxfIndexedBody
    {
        private readonly List<(int Delta, uint Number, PagedIndex<MxfExtent> Extents)> elements = [];
        private readonly MxfLocalSet[] segments;
        private readonly long origin;
        private readonly long end;
        private MxfFrameIndex index;
        private int segment;
        private long units;

        private MxfIndexedBody(MxfLocalSet[] segments, MxfFrameIndex index, long origin, long end)
        {
            this.segments = segments;
            this.index = index;
            this.origin = origin;
            this.end = end;
            SecondUnit = origin + index.UnitOffset(1);
        }

        internal long SecondUnit { get; }

        internal static MxfIndexedBody? Create(MxfLocalSet[] segments, long origin, long end)
        {
            if (segments.Length == 0 || MxfFrameIndex.Read(segments[0], 0) is not { Count: > 1 } index ||
                index.UnitOffset(0) != 0 || index.UnitOffset(1) <= 0 || index.UnitOffset(1) >= end - origin)
            {
                return null;
            }
            return new(segments, index, origin, end);
        }

        internal bool Map(long start, uint number, PagedIndex<MxfExtent> extents)
        {
            int delta = index.FindElement(start - origin);
            if (delta < 0) { return false; }
            elements.Add((delta, number, extents));
            return true;
        }

        internal async ValueTask<long> ReadRemainingAsync(MxfKlvReader reader, CancellationToken token)
        {
            long position = SecondUnit;
            if (elements.Count == 0) { return position; }
            int first = 1;
            while (true)
            {
                for (int unit = first; unit < index.Count; unit++)
                {
                    token.ThrowIfCancellationRequested();
                    long start = UnitStart(unit);
                    long limit = unit + 1 < index.Count ? UnitStart(unit + 1) : end;
                    if (start < position || limit <= start)
                    {
                        throw new InvalidDataException("The MXF edit units overlap or are out of order.");
                    }
                    for (int i = 0; i < elements.Count; i++)
                    {
                        (int delta, uint number, PagedIndex<MxfExtent> extents) = elements[i];
                        long relative = index.ElementOffset(unit, delta);
                        if (relative >= limit - start || start + relative < position)
                        {
                            throw new InvalidDataException("The MXF delta index points outside its edit unit or overlaps another element.");
                        }
                        MxfKlvHeader klv = await reader.ReadHeaderAsync(start + relative, limit, token).ConfigureAwait(false);
                        if (!klv.IsEssence || klv.Item != number)
                        {
                            throw new InvalidDataException("The MXF index does not point to the expected essence element.");
                        }
                        if (klv.Size > 0) { extents.Add(new(klv.Offset, klv.Size)); }
                        position = klv.End;
                    }
                }
                units += index.Count;
                segment++;
                if (segment >= segments.Length || MxfFrameIndex.Read(segments[segment], units) is not { } next)
                {
                    return position;
                }
                index = next;
                first = 0;
            }
        }

        private long UnitStart(int unit)
        {
            long offset = index.UnitOffset(unit);
            if ((ulong)offset >= (ulong)(end - origin))
            {
                throw new InvalidDataException("The MXF edit unit lies outside its body partition.");
            }
            return origin + offset;
        }
    }
}
