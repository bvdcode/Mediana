// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    internal static class H264ReferenceSyntax
    {
        internal const int MaximumFrameReferences = 16;
        internal const int MaximumFieldReferences = 32;

        public static int ReadActiveCount(ref H264BitReader bits, int defaultCount, bool overridden, bool fieldPicture)
        {
            int maximum = fieldPicture ? MaximumFieldReferences : MaximumFrameReferences;
            int count = overridden ? bits.ReadUe(maximum - 1) + 1 : defaultCount;
            if (count < 1 || count > maximum)
            {
                throw new InvalidDataException("The H.264 active reference count exceeds the picture's frame or field limit.");
            }
            return count;
        }

        public static IReadOnlyList<H264ReferenceModification> ReadModifications(ref H264BitReader bits, int activeCount,
            int maximumPictureNumber, bool fieldPicture = false, bool retain = true)
        {
            if (!bits.ReadFlag())
            {
                return [];
            }
            List<H264ReferenceModification>? result = retain ? [] : null;
            for (int count = 0; ; count++)
            {
                int operation = bits.ReadUe(3);
                if (operation == 3)
                {
                    return result is null ? [] : result.AsReadOnly();
                }
                if (count == activeCount)
                {
                    throw new InvalidDataException("Too many H.264 reference list modifications for the active list.");
                }
                int value = operation switch
                {
                    0 or 1 => bits.ReadUe(maximumPictureNumber - 1),
                    2 => bits.ReadUe(fieldPicture ? 31 : 15),
                    _ => throw new InvalidDataException("Invalid H.264 reference list modification.")
                };
                result?.Add(new H264ReferenceModification(operation, value));
            }
        }

        public static IReadOnlyList<H264MemoryOperation> ReadMarking(ref H264BitReader bits, int maximumPictureNumber,
            int maximumOperations, out bool resetsReferences, bool fieldPicture = false, bool retain = true)
        {
            resetsReferences = false;
            List<H264MemoryOperation>? result = retain ? [] : null;
            for (int count = 0; ; count++)
            {
                int operation = bits.ReadUe(6);
                if (operation == 0)
                {
                    return result is null ? [] : result.AsReadOnly();
                }
                if (count == maximumOperations)
                {
                    throw new NotSupportedException("H.264 reference marking exceeds the configured operation limit.");
                }
                int difference = operation is 1 or 3 ? bits.ReadUe(maximumPictureNumber - 1) : 0;
                int longTermPicture = operation == 2 ? bits.ReadUe(fieldPicture ? 31 : 15) : 0;
                int longTermFrame = operation is 3 or 6 ? bits.ReadUe(15) : 0;
                int maximumLongTerm = operation == 4 ? bits.ReadUe(16) : 0;
                resetsReferences |= operation == 5;
                result?.Add(new H264MemoryOperation(operation, difference, longTermPicture, longTermFrame, maximumLongTerm));
            }
        }
    }
}
