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
            H264PictureReferences slice = ReferenceLists(macroblock);
            H264PictureIdentity?[] identities = list switch
            {
                H264ReferenceList.L0 => slice.L0,
                H264ReferenceList.L1 => slice.L1,
                _ => throw new ArgumentOutOfRangeException(nameof(list))
            };
            bool adaptiveField = Layout.MacroblockAdaptiveFrameField && Grid.IsField(macroblock);
            int storedIndex = adaptiveField ? index >> 1 : index;
            if ((uint)storedIndex >= (uint)identities.Length || identities[storedIndex] is not H264PictureIdentity identity)
            {
                throw new InvalidDataException("The H.264 co-located motion has no reference identity.");
            }
            if (adaptiveField)
            {
                H264PictureStructure structure = ((macroblock + index) & 1) switch
                {
                    0 => H264PictureStructure.TopField,
                    1 => H264PictureStructure.BottomField,
                    _ => throw new InvalidOperationException("Invalid H.264 reference field parity.")
                };
                return identity.ForStructure(structure);
            }
            return identity;
        }

        public H264PictureReferences ReferenceLists(int macroblock)
        {
            if (SliceMap is H264SliceMap map)
            {
                return referenceSlices[map.Owners[macroblock]];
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
