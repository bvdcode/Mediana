// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal class H264AnnexBPictureClassifier(H264Configuration opening, H264DecoderOptions options)
    {
        private static ReadOnlySpan<byte> Prefix => [0, 0, 1];
        private readonly H264Configuration startupConfiguration = opening;
        private H264Configuration configuration = opening;
        private bool identifyPictures = RequiresPictureHeaders(opening);
        private H264SliceHeader? previous;

        public StartCodeUnitKind Classify(ReadOnlySpan<byte> unit)
        {
            int type = H264Nal.Type(unit);
            switch (type)
            {
                case 7 or 8:
                    int end = unit.IndexOf(Prefix);
                    if (end < 0)
                    {
                        return StartCodeUnitKind.Incomplete;
                    }
                    while (end > 1 && unit[end - 1] == 0)
                    {
                        end--;
                    }
                    configuration = configuration.WithParameterSet(unit[..end], options.HeaderLimits);
                    identifyPictures = RequiresPictureHeaders(configuration);
                    previous = null;
                    return StartCodeUnitKind.NextPicturePrefix;
                case 6 or 9:
                    previous = null;
                    return StartCodeUnitKind.NextPicturePrefix;
                case 1 or 5 when unit.Length < 2:
                    return StartCodeUnitKind.Incomplete;
                case 1 or 5 when identifyPictures:
                    return ClassifyPicture(unit, type);
                case 1 or 5:
                    return (unit[1] & 128) != 0 ? StartCodeUnitKind.Picture : StartCodeUnitKind.PictureContinuation;
                default:
                    return StartCodeUnitKind.Other;
            }
        }

        public void Reset()
        {
            configuration = startupConfiguration;
            identifyPictures = RequiresPictureHeaders(configuration);
            previous = null;
        }

        private static bool RequiresPictureHeaders(H264Configuration parameters) =>
            parameters.Sequences.Values.Any(sequence => sequence.AllowsArbitrarySliceOrder || sequence.SeparateColourPlane);

        private StartCodeUnitKind ClassifyPicture(ReadOnlySpan<byte> unit, int type)
        {
            H264BitReader bits = H264Nal.Payload(unit, type);
            H264SliceHeader current;
            try
            {
                current = H264SliceHeaderReader.Read(ref bits, configuration, unit[0], options.MaxReferenceOperations);
            }
            catch (InvalidDataException) when (bits.NeedsMoreInput)
            {
                return StartCodeUnitKind.Incomplete;
            }
            bool continuation = previous is H264SliceHeader prior && H264SliceHeaders.IsSamePicture(prior, current);
            previous = current;
            return continuation ? StartCodeUnitKind.PictureContinuation : StartCodeUnitKind.Picture;
        }
    }
}
