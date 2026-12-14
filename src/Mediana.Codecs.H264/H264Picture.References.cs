// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        private readonly List<H264PictureReferences> referenceSlices = [];

        public H264PictureIdentity Identity { get; } = new();

        public void CaptureReferences(int firstMacroblock, IReadOnlyList<H264ReferencePicture?> l0, IReadOnlyList<H264ReferencePicture?> l1)
        {
            if ((uint)firstMacroblock >= (uint)macroblocks || (SliceMap is null &&
                (referenceSlices.Count == 0 ? firstMacroblock != 0 : firstMacroblock <= referenceSlices[^1].FirstMacroblock)))
            {
                throw new ArgumentOutOfRangeException(nameof(firstMacroblock), "H.264 reference lists must cover ordered, distinct slice starts from macroblock zero.");
            }
            referenceSlices.Add(new H264PictureReferences(firstMacroblock, Capture(l0), Capture(l1)));
        }

        public H264PictureIdentity ReferenceIdentity(H264ReferenceList list, int index, int macroblock = 0)
        {
            bool adaptiveField = Layout.MacroblockAdaptiveFrameField && Grid.IsField(macroblock);
            return ReferenceLists(macroblock).Resolve(list, index, macroblock, adaptiveField);
        }

        public H264PictureReferences ReferenceLists(int macroblock)
        {
            if (SliceMap is H264SliceMap map)
            {
                return referenceSlices[map.Owners[macroblock]];
            }
            if (referenceSlices.Count == 1 && macroblock >= 0)
            {
                return referenceSlices[0];
            }
            int low = 0;
            int high = referenceSlices.Count;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (referenceSlices[middle].FirstMacroblock <= macroblock)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }
            if (low == 0)
            {
                throw new InvalidDataException("The H.264 co-located macroblock has no reference list.");
            }
            return referenceSlices[low - 1];
        }

        private static H264PictureIdentity?[] Capture(IReadOnlyList<H264ReferencePicture?> references)
        {
            if (references.Count > 32)
            {
                throw new InvalidDataException("The H.264 reference list exceeds its supported size.");
            }
            H264PictureIdentity?[] result = new H264PictureIdentity?[references.Count];
            for (int index = 0; index < result.Length; index++)
            {
                result[index] = references[index]?.Identity;
            }
            return result;
        }
    }
}
