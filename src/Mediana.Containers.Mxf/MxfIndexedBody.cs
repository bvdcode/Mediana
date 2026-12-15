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

        private MxfIndexedBody(MxfLocalSet[] segments, int segment, MxfFrameIndex index, long origin, long end)
        {
            this.segments = segments;
            this.segment = segment;
            this.index = index;
            this.origin = origin;
            this.end = end;
            SecondUnit = origin + index.UnitOffset(1);
        }

        internal long SecondUnit { get; }

        internal static MxfIndexedBody? Create(MxfLocalSet[] segments, ref int segment, MxfBodyPartition part, long start)
        {
            long completeBody = segments.Length == 1 && part.StreamOffset == 0 && part.Next?.Next is null
                ? part.End - start : 0;
            while (segment < segments.Length)
            {
                if (MxfFrameIndex.Read(segments[segment], completeBody) is not { } index) { return null; }
                long offset = index.UnitOffset(0);
                if (offset < part.StreamOffset)
                {
                    segment++;
                    continue;
                }
                if (offset != part.StreamOffset || offset > start || index.Count < 2 || index.UnitOffset(1) <= offset ||
                    index.UnitOffset(1) - offset >= part.End - start)
                {
                    return null;
                }
                return new(segments, segment, index, start - offset, part.End);
            }
            return null;
        }

        internal bool Map(long start, uint number, PagedIndex<MxfExtent> extents)
        {
            int delta = index.FindElement(start - origin - index.UnitOffset(0));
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
                for (long unit = first; unit < index.Count; unit++)
                {
                    token.ThrowIfCancellationRequested();
                    long start = UnitStart(unit);
                    if (start == end) { return position; }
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
                segment++;
                if (segment >= segments.Length || MxfFrameIndex.Read(segments[segment]) is not { } next ||
                    next.Start - index.Count != index.Start || next.UnitOffset(0) >= end - origin)
                {
                    return position;
                }
                index = next;
                first = 0;
            }
        }

        private long UnitStart(long unit)
        {
            long offset = index.UnitOffset(unit);
            if ((ulong)offset > (ulong)(end - origin))
            {
                throw new InvalidDataException("The MXF edit unit lies outside its body partition.");
            }
            return origin + offset;
        }
    }
}
