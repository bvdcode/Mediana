// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal record H264PictureReferences(int FirstMacroblock, H264PictureIdentity?[] L0, H264PictureIdentity?[] L1)
    {
        public H264PictureIdentity Resolve(H264ReferenceList list, int index, int macroblock, bool adaptiveField)
        {
            H264PictureIdentity?[] identities = list switch
            {
                H264ReferenceList.L0 => L0,
                H264ReferenceList.L1 => L1,
                _ => throw new ArgumentOutOfRangeException(nameof(list))
            };
            int storedIndex = adaptiveField ? index >> 1 : index;
            if ((uint)storedIndex >= (uint)identities.Length || identities[storedIndex] is not H264PictureIdentity identity)
            {
                throw new InvalidDataException("The H.264 co-located motion has no reference identity.");
            }
            return adaptiveField ? identity.ForAdaptiveField(macroblock, index) : identity;
        }
    }
}
