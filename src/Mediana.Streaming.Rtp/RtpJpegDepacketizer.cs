// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Jpeg;

namespace Mediana.Streaming.Rtp
{
    internal class RtpJpegDepacketizer(EncodedStreamInfo stream, int? declaredWidth, int? declaredHeight, MediaBufferAllocator allocator) : IRtpDepacketizer
    {
        private static ReadOnlySpan<byte> EndOfImage => [255, 217];
        private readonly RtpPayloadAssembly assembly = new(allocator);
        private readonly Dictionary<byte, RtpJpegQuantization> knownTables = [];
        private MediaPacket? pending;
        private uint? rtpTime;
        private int lastPictureBytes;
        private RtpJpegFrameHeader frame;
        private (int Width, int Height)? onvifDimensions;
        private RtpJpegQuantization? quantization;
        private int headerLength;
        private int scanLength;
        private bool damaged;

        public EncodedStreamInfo Stream => stream;

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            if (pending is not null)
            {
                throw new InvalidOperationException("Read the previous RTP/JPEG picture before pushing another.");
            }
            if (rtpTime != packet.Timestamp)
            {
                onvifDimensions = null;
                rtpTime = packet.Timestamp;
                damaged = true;
                scanLength = 0;
                assembly.Clear();
            }
            onvifDimensions = RtpJpegDimensions.Read(packet) ?? onvifDimensions;
            ReadOnlySpan<byte> data = packet.Payload.Span;
            if (data.IsEmpty && packet.HeaderExtensionProfile is 0xffd8 or 0xffff)
            {
                if (missingPackets != 0)
                {
                    damaged = true;
                }
                if (packet.Marker && !damaged && scanLength != 0)
                {
                    FinishFrame(timestamp);
                }
                return;
            }
            RtpJpegFrameHeader incoming = RtpJpegFrameHeader.Read(data, out int offset, out int start);
            if (offset == 0)
            {
                assembly.Clear();
                frame = incoming;
                scanLength = 0;
                damaged = !BeginFrame(ref data, start);
                start = 0;
            }
            else if (missingPackets != 0 || offset != scanLength)
            {
                damaged = true;
                assembly.Clear();
            }
            else if (frame != incoming)
            {
                throw new InvalidDataException("The RTP/JPEG header changed between fragments of a picture.");
            }

            if (!damaged)
            {
                ReadOnlySpan<byte> fragment = data[start..];
                scanLength += fragment.Length;
                if (scanLength > 1 << 24)
                {
                    throw new InvalidDataException("The RTP/JPEG scan exceeds the 24-bit fragment extent.");
                }
                assembly.Append(fragment);
                if (packet.Marker)
                {
                    FinishFrame(timestamp);
                }
            }
        }

        private bool BeginFrame(ref ReadOnlySpan<byte> data, int start)
        {
            data = data[start..];
            if (frame.Quality < 128)
            {
                if (!knownTables.TryGetValue(frame.Quality, out RtpJpegQuantization? generated))
                {
                    byte[] tables = new byte[128];
                    JpegStandardTables.Quantization(frame.Quality, tables, zigzag: true);
                    generated = new(0, 2, tables);
                    knownTables.Add(frame.Quality, generated);
                }
                ReserveHeader(generated);
                return true;
            }
            if (data.Length < 4)
            {
                throw new InvalidDataException("The RTP/JPEG quantization header is truncated.");
            }
            int precision = data[1] & 3;
            int bytes = BinaryPrimitives.ReadUInt16BigEndian(data[2..]);
            data = data[4..];
            if (bytes > data.Length)
            {
                throw new InvalidDataException("The RTP/JPEG quantization tables are truncated.");
            }

            if (bytes == 0)
            {
                if (frame.Quality == 255)
                {
                    throw new InvalidDataException("Dynamic RTP/JPEG quantization tables must accompany the picture.");
                }
                if (!knownTables.TryGetValue(frame.Quality, out RtpJpegQuantization? cached))
                {
                    return false;
                }
                ReserveHeader(cached);
                return true;
            }

            int single = 64 * (1 + (precision & 1));
            int expected = single + 64 * (1 + (precision >> 1));
            if (bytes != expected && bytes != single)
            {
                throw new InvalidDataException("The RTP/JPEG quantization table lengths do not match their precision.");
            }
            int count = bytes == single ? 1 : 2;
            precision &= count == 1 ? 1 : 3;
            ReadOnlySpan<byte> values = data[..bytes];
            data = data[bytes..];
            if (frame.Quality == 255 && quantization is not null && quantization.Precision == precision &&
                values.SequenceEqual(quantization.Tables))
            {
                ReserveHeader(quantization);
            }
            else if (frame.Quality < 255 && knownTables.TryGetValue(frame.Quality, out RtpJpegQuantization? previous))
            {
                if (previous.Precision != precision || !values.SequenceEqual(previous.Tables))
                {
                    throw new InvalidDataException("The RTP/JPEG tables changed for a static quality identifier.");
                }
                ReserveHeader(previous);
            }
            else
            {
                RtpJpegQuantization current = new(precision, count, values.ToArray());
                if (frame.Quality < 255)
                {
                    knownTables.Add(frame.Quality, current);
                }
                ReserveHeader(current);
            }
            return true;
        }

        private void ReserveHeader(RtpJpegQuantization tables)
        {
            quantization = tables;
            headerLength = RtpJpegScanHeader.GetLength(frame, tables);
            _ = assembly.Reserve(headerLength, lastPictureBytes);
        }

        private void FinishFrame(MediaTimestamp timestamp)
        {
            if (scanLength == 0)
            {
                throw new InvalidDataException("The RTP/JPEG picture has no entropy-coded scan.");
            }
            int width = frame.Width == 0 ? onvifDimensions?.Width ?? declaredWidth ?? 0 : frame.Width;
            int height = frame.Height == 0 ? onvifDimensions?.Height ?? declaredHeight ?? 0 : frame.Height;
            if (width is <= 0 or > ushort.MaxValue || height is <= 0 or > ushort.MaxValue)
            {
                throw new NotSupportedException("The dimensions of the RTP/JPEG picture cannot be represented.");
            }
            RtpJpegScanHeader.Write(assembly.Data[..headerLength], frame with { Width = width, Height = height }, quantization!);
            ReadOnlySpan<byte> scan = assembly.Data[headerLength..];
            int eoi = scan.EndsWith(EndOfImage) ? scan.Length - EndOfImage.Length : scan.IndexOf(EndOfImage);
            int length;
            if (eoi >= 0)
            {
                length = headerLength + eoi + EndOfImage.Length;
            }
            else
            {
                assembly.Append(EndOfImage);
                length = assembly.Length;
            }
            lastPictureBytes = (int)Math.Min(Array.MaxLength, length + (long)(length >> 3));
            using WritableMediaBuffer jpeg = assembly.Detach();
            pending = new(stream.StreamIndex, jpeg, length, timestamp, isKeyFrame: true, decodeTime: timestamp);
            rtpTime = null;
        }

        public MediaPacket? Read()
        {
            MediaPacket? packet = pending;
            pending = null;
            return packet;
        }

        public void Dispose()
        {
            pending?.Dispose();
            pending = null;
            assembly.Dispose();
            knownTables.Clear();
            GC.SuppressFinalize(this);
        }
    }
}
