// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.MpegTs
{
    internal class MpegPictureScanner(bool mpeg2)
    {
        private const int Lookahead = 9;
        private static ReadOnlySpan<byte> Prefix => [0, 0, 1];
        private readonly List<MpegPictureAccessUnit> pictures = [];
        private MpegPictureAccessUnit? current;
        private long pictureStart;
        private int rateNumerator;
        private int rateDenominator;
        private int rateExtensionNumerator = 1;
        private int rateExtensionDenominator = 1;
        private bool hasSequence;
        private bool progressiveSequence;
        private long resumeScan;

        public int Scan(ReadOnlySpan<byte> window, long position, bool final)
        {
            int advance = final ? window.Length : Math.Max(0, window.Length - Lookahead);
            ScanWindow(window, advance, position);
            return advance;
        }

        public IReadOnlyList<MpegPictureAccessUnit> Complete(MpegPayloadMap payload, bool partial, CancellationToken token)
        {
            if (partial)
            {
                MpegSystemsVideoIndex.TrimPendingPictures(pictures, current, token);
            }
            else
            {
                FinishPicture(payload.Length);
                if (pictures.Count == 0 || pictureStart != payload.Length)
                {
                    throw new InvalidDataException("The MPEG video stream ends without a complete coded picture.");
                }
            }
            for (int i = 0; i < pictures.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                MpegPictureAccessUnit picture = pictures[i];
                pictures[i] = picture with { Mark = payload.TakeMark(picture.HeaderOffset) };
            }
            return pictures;
        }

        private void ScanWindow(ReadOnlySpan<byte> window, int advance, long position)
        {
            int offset = (int)Math.Max(0, resumeScan - position);
            while (offset < advance)
            {
                int next = window[offset..].IndexOf(Prefix);
                if (next < 0 || offset + next >= advance) { return; }
                offset += next;
                if (window.Length - offset < 4)
                {
                    throw new InvalidDataException("The MPEG video start code is truncated.");
                }
                Accept(window[offset + 3], window[(offset + 4)..], position + offset);
                offset += 4;
                resumeScan = position + offset;
            }
        }

        private void Accept(byte code, ReadOnlySpan<byte> header, long offset)
        {
            switch (code)
            {
                case 0xb3:
                    FinishPicture(offset);
                    if (header.Length < 4) { throw new InvalidDataException("The MPEG sequence header is truncated."); }
                    (rateNumerator, rateDenominator) = MpegVideoSequence.ReadRate(header[3] & 15);
                    hasSequence = true;
                    rateExtensionNumerator = rateExtensionDenominator = 1;
                    progressiveSequence = !mpeg2;
                    break;
                case 0xb8:
                    FinishPicture(offset);
                    break;
                case 0:
                    FinishPicture(offset);
                    if (header.Length < 2 || rateNumerator == 0)
                    {
                        throw new InvalidDataException("The MPEG picture has no complete opening header or sequence clock.");
                    }
                    int coding = header[1] >> 3 & 7;
                    if (coding == 0 || coding > (mpeg2 ? 3 : 4))
                    {
                        throw new InvalidDataException("The MPEG picture coding type is reserved.");
                    }
                    TimeBase clock = new(rateDenominator * rateExtensionDenominator, 2 * rateNumerator * rateExtensionNumerator);
                    current = new(pictureStart, 0, offset, clock, coding,
                        (header[0] << 2) | (header[1] >> 6), hasSequence);
                    break;
                case 0xb5 when mpeg2:
                    ReadExtension(header);
                    break;
            }
        }

        private void ReadExtension(ReadOnlySpan<byte> header)
        {
            if (header.IsEmpty) { throw new InvalidDataException("The MPEG-2 extension start code is truncated."); }
            switch (header[0] >> 4)
            {
                case 1 when current is null:
                    if (header.Length < 6) { throw new InvalidDataException("The MPEG-2 sequence extension is truncated."); }
                    progressiveSequence = (header[1] & 8) != 0;
                    rateExtensionNumerator = 1 + (header[5] >> 5 & 3);
                    rateExtensionDenominator = 1 + (header[5] & 31);
                    break;
                case 8 when current is MpegPictureAccessUnit picture:
                    if (header.Length < 5) { throw new InvalidDataException("The MPEG-2 picture coding extension is truncated."); }
                    int structure = header[2] & 3;
                    bool repeat = (header[3] & 2) != 0;
                    bool topFirst = (header[3] & 128) != 0;
                    int fields = structure switch
                    {
                        1 or 2 => 1,
                        3 when !repeat => 2,
                        3 when !progressiveSequence => 3,
                        3 when topFirst => 6,
                        3 => 4,
                        _ => throw new InvalidDataException("The MPEG-2 picture structure is reserved.")
                    };
                    current = picture with { PictureStructure = structure, Fields = fields };
                    break;
            }
        }

        private void FinishPicture(long end)
        {
            if (current is not MpegPictureAccessUnit picture) { return; }
            pictures.Add(picture with { End = end });
            current = null;
            pictureStart = end;
            hasSequence = false;
        }
    }
}
