// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal partial class H264ReferenceBuffer
    {
        public IReadOnlyList<H264ReferencePicture?> GetList0(H264SliceHeader header)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ValidateSequence(header);
            if (header.Kind is H264SliceKind.I or H264SliceKind.Si)
            {
                return [];
            }
            if (header.Kind is not (H264SliceKind.P or H264SliceKind.Sp))
            {
                throw new InvalidDataException("Invalid active H.264 P reference list.");
            }
            if (header.Layout.IsField)
            {
                return GetFieldList0(header);
            }
            int maximum = 1 << header.Sequence.FrameNumberBits;
            IReadOnlyList<H264ReferencePicture> frames = GetFrames(references);
            List<H264ReferencePicture?> list = new(frames.Count);
            for (int index = 0; index < frames.Count; index++)
            {
                H264ReferencePicture frame = frames[index];
                int position = 0;
                if (frame.LongTermIndex is null)
                {
                    int pictureNumber = frame.PictureNumber(header.FrameNumber, maximum);
                    while (position < list.Count && list[position] is { LongTermIndex: null } current &&
                        current.PictureNumber(header.FrameNumber, maximum) > pictureNumber)
                    {
                        position++;
                    }
                }
                else
                {
                    int longTermIndex = frame.LongTermIndex.Value;
                    while (position < list.Count && (list[position]?.LongTermIndex is null ||
                        list[position]!.LongTermIndex <= longTermIndex))
                    {
                        position++;
                    }
                }
                list.Insert(position, frame);
            }
            return ModifyList(list, header, header.ActiveReferencesL0, header.ReferenceModifications);
        }

        public H264BidirectionalReferences GetBidirectionalLists(H264SliceHeader header, H264PictureOrder order)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ValidateSequence(header);
            if (header.Kind != H264SliceKind.B || references.Count == 0)
            {
                throw new InvalidDataException("Invalid H.264 B reference lists.");
            }
            if (header.Layout.IsField)
            {
                return GetFieldBidirectionalLists(header, order);
            }
            IReadOnlyList<H264ReferencePicture> frames = GetFrames(references);
            List<H264ReferencePicture> l0Before = [];
            List<H264ReferencePicture> l0After = [];
            List<H264ReferencePicture> l1Before = [];
            List<H264ReferencePicture> l1After = [];
            List<H264ReferencePicture> longTerm = [];
            for (int index = 0; index < frames.Count; index++)
            {
                H264ReferencePicture value = frames[index];
                if (value.LongTermIndex is not null)
                {
                    InsertLongTerm(longTerm, value);
                    continue;
                }
                if (header.Sequence.PictureOrderType == 0 && value.IsNonExisting)
                {
                    continue;
                }
                if (value.Order.Value < order.Value)
                {
                    InsertDescending(l0Before, value);
                    InsertDescending(l1After, value);
                }
                else
                {
                    InsertAscending(l0After, value);
                    if (value.Order.Value > order.Value)
                    {
                        InsertAscending(l1Before, value);
                    }
                    else
                    {
                        InsertDescending(l1After, value);
                    }
                }
            }
            List<H264ReferencePicture?> l0 = Combine(l0Before, l0After, longTerm);
            List<H264ReferencePicture?> l1 = Combine(l1Before, l1After, longTerm);
            if (l1.Count > 1 && SameReferences(l0, l1))
            {
                (l1[0], l1[1]) = (l1[1], l1[0]);
            }
            return new H264BidirectionalReferences(
                ModifyList(l0, header, header.ActiveReferencesL0, header.ReferenceModifications),
                ModifyList(l1, header, header.ActiveReferencesL1, header.ReferenceModificationsL1));
        }

        private static List<H264ReferencePicture?> Combine(
            List<H264ReferencePicture> first, List<H264ReferencePicture> second,
            List<H264ReferencePicture> longTerm)
        {
            List<H264ReferencePicture?> result = new(first.Count + second.Count + longTerm.Count);
            Append(result, first);
            Append(result, second);
            Append(result, longTerm);
            return result;
        }

        private static void Append(List<H264ReferencePicture?> destination, List<H264ReferencePicture> source)
        {
            for (int index = 0; index < source.Count; index++)
            {
                destination.Add(source[index]);
            }
        }

        private static bool SameReferences(List<H264ReferencePicture?> first, List<H264ReferencePicture?> second)
        {
            if (first.Count != second.Count)
            {
                return false;
            }
            for (int index = 0; index < first.Count; index++)
            {
                if (!Equals(first[index], second[index]))
                {
                    return false;
                }
            }
            return true;
        }

        private static void InsertLongTerm(List<H264ReferencePicture> list, H264ReferencePicture value)
        {
            int index = 0;
            int longTermIndex = value.LongTermIndex!.Value;
            while (index < list.Count && list[index].LongTermIndex!.Value <= longTermIndex)
            {
                index++;
            }
            list.Insert(index, value);
        }

        private static void InsertAscending(List<H264ReferencePicture> list, H264ReferencePicture value)
        {
            int index = 0;
            while (index < list.Count && list[index].Order.Value <= value.Order.Value)
            {
                index++;
            }
            list.Insert(index, value);
        }

        private static void InsertDescending(List<H264ReferencePicture> list, H264ReferencePicture value)
        {
            int index = 0;
            while (index < list.Count && list[index].Order.Value >= value.Order.Value)
            {
                index++;
            }
            list.Insert(index, value);
        }

        private static IReadOnlyList<H264ReferencePicture?> ModifyList(List<H264ReferencePicture?> list,
            H264SliceHeader header, int activeCount, IReadOnlyList<H264ReferenceModification> modifications)
        {
            if (activeCount is < 1 or > 32 || modifications.Count > activeCount)
            {
                throw new InvalidDataException("Invalid H.264 active reference count or list modifications.");
            }
            H264ReferencePicture[] candidates = modifications.Count == 0 ? [] : list.OfType<H264ReferencePicture>().ToArray();
            ResizeList(list, activeCount);
            H264ReferenceNumbering numbering = new(header);
            int maximum = numbering.MaximumPictureNumber;
            int predicted = numbering.CurrentPictureNumber;
            for (int index = 0; index < modifications.Count; index++)
            {
                H264ReferenceModification modification = modifications[index];
                H264ReferencePicture selected;
                switch (modification.Operation)
                {
                    case 0:
                    case 1:
                        if (modification.Value < 0 || modification.Value >= maximum)
                        {
                            throw new InvalidDataException("Invalid H.264 reference picture number difference.");
                        }
                        int difference = modification.Value + 1;
                        predicted = modification.Operation == 0 ? (predicted - difference + maximum) % maximum
                            : (predicted + difference) % maximum;
                        int number = predicted > numbering.CurrentPictureNumber ? predicted - maximum : predicted;
                        selected = FindShort(candidates, number, numbering);
                        break;
                    case 2:
                        selected = FindLong(candidates, modification.Value, numbering);
                        break;
                    default:
                        throw new InvalidDataException("Invalid H.264 reference list modification.");
                }
                if (selected.IsNonExisting)
                {
                    throw new InvalidDataException("An H.264 reference list modification cannot select a non-existing picture.");
                }
                list.Insert(index, selected);
                for (int position = list.Count - 1; position > index; position--)
                {
                    if (ReferenceEquals(list[position]?.Identity, selected.Identity))
                    {
                        list.RemoveAt(position);
                    }
                }
                ResizeList(list, activeCount);
            }
            if (header.Sequence.FrameNumberGapsAllowed)
            {
                for (int index = 0; index < list.Count; index++)
                {
                    if (list[index] is { IsNonExisting: true })
                    {
                        list[index] = null;
                    }
                }
            }
            return list.AsReadOnly();
        }

        private static void ResizeList(List<H264ReferencePicture?> list, int count)
        {
            if (list.Count > count)
            {
                list.RemoveRange(count, list.Count - count);
            }
            while (list.Count < count)
            {
                list.Add(null);
            }
        }
    }
}
