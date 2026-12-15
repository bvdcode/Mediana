// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Formats.Video
{
    internal class AvcHeaderProbe(
        Func<long, Memory<byte>, CancellationToken, ValueTask> readExactlyAsync, MediaBufferAllocator allocator) : IDisposable
    {
        protected const int HeaderBytes = 64;
        protected const int ReadAheadBytes = 4096;
        private const int FramingPrefixBytes = 5;
        private const int StartCodeBytes = 3;
        private WritableMediaBuffer buffer = allocator.Allocate(ReadAheadBytes);
        private long end;
        private long window = -1;
        private int available;

        public async ValueTask<H264SliceTiming> ReadAsync(long offset, int length, bool first,
            AvcParameterSets parameters, CancellationToken token)
        {
            end = checked(offset + length);
            if (first)
            {
                ReadOnlyMemory<byte> prefix = await PeekAsync(offset, FramingPrefixBytes, token).ConfigureAwait(false);
                parameters.SelectPacketFraming(prefix.Span, length);
            }
            int lengthSize = parameters.LengthSize;
            long position = offset;
            while (position < end)
            {
                token.ThrowIfCancellationRequested();
                long nalStart;
                int nalLength;
                if (lengthSize == 0)
                {
                    nalStart = await FindAnnexBUnitAsync(position, requireLeadingZeros: position == offset, token).ConfigureAwait(false);
                    if (nalStart == end) { break; }
                    nalLength = (int)(end - nalStart);
                }
                else
                {
                    ReadOnlyMemory<byte> size = await PeekAsync(position, lengthSize, token).ConfigureAwait(false);
                    if (size.Length != lengthSize) { break; }
                    nalStart = position + lengthSize;
                    uint unitLength = H264NalReader.ReadLength(size.Span, lengthSize);
                    if (unitLength == 0 || unitLength > end - nalStart)
                    {
                        throw new InvalidDataException("The AVC NAL unit exceeds its packet.");
                    }
                    nalLength = (int)unitLength;
                }

                ReadOnlyMemory<byte> header = await PeekAsync(nalStart, Math.Min(nalLength, HeaderBytes), token, reusePartial: true).ConfigureAwait(false);
                int type = H264Nal.Type(header.Span);
                if (type is 1 or 5)
                {
                    bool annexB = lengthSize == 0;
                    H264Configuration configuration = parameters.Configuration;
                    H264SliceTiming picture = ReadSlicePrefix(header.Span, type, configuration, annexB, header.Length == nalLength)
                        ?? await ReadLongSliceAsync(nalStart, header.Length, nalLength, annexB, type, configuration, token).ConfigureAwait(false);
                    if (picture.FirstMacroblock != 0 && !picture.Sequence.AllowsArbitrarySliceOrder)
                    {
                        throw new InvalidDataException("An AVC packet must begin with the first slice of its picture.");
                    }
                    return picture;
                }

                if (type is 7 or 8)
                {
                    position = await ReadParameterSetAsync(nalStart, nalLength, lengthSize, parameters, token).ConfigureAwait(false);
                }
                else
                {
                    position = lengthSize == 0 ? nalStart + 1 : nalStart + nalLength;
                }
                if (position == end) { break; }
            }
            throw new InvalidDataException("The AVC packet does not contain a complete opening slice header.");
        }

        private async ValueTask<H264SliceTiming> ReadLongSliceAsync(long start, int read, int length, bool annexB, int type,
            H264Configuration configuration, CancellationToken token)
        {
            H264SliceTiming? picture = null;
            while (picture is null)
            {
                token.ThrowIfCancellationRequested();
                read = (int)Math.Min((long)read * 2, length);
                using WritableMediaBuffer bytes = allocator.Allocate(read);
                await readExactlyAsync(start, bytes.Memory[..read], token).ConfigureAwait(false);
                picture = ReadSlicePrefix(bytes.Span[..read], type, configuration, annexB, read == length);
            }
            return picture.Value;
        }

        private static H264SliceTiming? ReadSlicePrefix(ReadOnlySpan<byte> bytes, int type, H264Configuration configuration,
            bool annexB, bool complete)
        {
            int boundary = annexB ? bytes.IndexOf(H264NalReader.StartCode) : -1;
            if (boundary >= 0)
            {
                bytes = bytes[..boundary];
                complete = true;
            }
            H264BitReader bits = H264Nal.Payload(bytes, type);
            try
            {
                return H264SliceHeaderReader.ReadTiming(ref bits, configuration, bytes[0]);
            }
            catch (InvalidDataException) when (!complete && bits.NeedsMoreInput)
            {
                return null;
            }
        }

        private async ValueTask<long> ReadParameterSetAsync(long start, int length, int lengthSize,
            AvcParameterSets parameters, CancellationToken token)
        {
            const int limit = ushort.MaxValue;
            if (lengthSize != 0)
            {
                if (length > limit) { throw new NotSupportedException("The AVC parameter set cannot fit in an avcC length field."); }
                ReadOnlyMemory<byte> payload = await PeekAsync(start, length, token).ConfigureAwait(false);
                parameters.Add(payload.Span);
                return start + length;
            }

            ReadOnlyMemory<byte> bytes = await PeekAsync(start, HeaderBytes, token, reusePartial: true).ConfigureAwait(false);
            int prefix = bytes.Span.IndexOf(H264NalReader.StartCode);
            while (prefix < 0 && start + bytes.Length != end && bytes.Length < limit + StartCodeBytes)
            {
                bytes = await PeekAsync(start, Math.Min(2 * bytes.Length, limit + StartCodeBytes), token).ConfigureAwait(false);
                prefix = bytes.Span.IndexOf(H264NalReader.StartCode);
            }
            int count = prefix >= 0 ? prefix : bytes.Length;
            ReadOnlySpan<byte> nal = bytes.Span[..count].TrimEnd((byte)0);
            if (nal.Length > limit || prefix < 0 && start + bytes.Length != end)
            {
                throw new NotSupportedException("The AVC parameter set cannot fit in an avcC length field.");
            }
            parameters.Add(nal);
            return start + count;
        }

        private async ValueTask<long> FindAnnexBUnitAsync(long position, bool requireLeadingZeros, CancellationToken token)
        {
            int request = requireLeadingZeros ? HeaderBytes : ReadAheadBytes;
            while (position < end)
            {
                ReadOnlyMemory<byte> bytes = await PeekAsync(position, request, token, reusePartial: true).ConfigureAwait(false);
                int prefix = bytes.Span.IndexOf(H264NalReader.StartCode);
                if (prefix >= 0)
                {
                    if (requireLeadingZeros && bytes.Span[..prefix].IndexOfAnyExcept((byte)0) >= 0)
                    {
                        throw new InvalidDataException("The AVC packet does not begin with an Annex B start code.");
                    }
                    return position + prefix + StartCodeBytes;
                }

                if (position + bytes.Length == end)
                {
                    break;
                }
                int advance = bytes.Length - (StartCodeBytes - 1);
                if (requireLeadingZeros && bytes.Span[..advance].IndexOfAnyExcept((byte)0) >= 0)
                {
                    throw new InvalidDataException("The AVC packet does not begin with an Annex B start code.");
                }
                position += advance;
                request = ReadAheadBytes;
            }
            return end;
        }

        protected ReadOnlySpan<byte> WindowAt(long start) => buffer.Span[(int)(start - window)..];

        protected bool Contains(long position, int length) =>
            position >= window && position - window <= available - length;

        private async ValueTask<ReadOnlyMemory<byte>> PeekAsync(long position, int requested, CancellationToken token, bool reusePartial = false)
        {
            int length = (int)Math.Min(requested, end - position);
            long offset = position - window;
            if (offset >= 0 && offset < available &&
                (available - offset >= length || reusePartial && available - offset >= StartCodeBytes))
            {
                return buffer.Memory.Slice((int)offset, Math.Min(length, available - (int)offset));
            }
            int read = (int)Math.Min(Math.Max(length, HeaderBytes), end - position);
            await ReadWindowAsync(position, read, token).ConfigureAwait(false);
            return buffer.Memory[..length];
        }

        protected async ValueTask ReadWindowAsync(long position, int length, CancellationToken token)
        {
            if (length > buffer.Memory.Length)
            {
                WritableMediaBuffer larger = allocator.Allocate(length);
                buffer.Dispose();
                buffer = larger;
                available = 0;
            }
            await readExactlyAsync(position, buffer.Memory[..length], token).ConfigureAwait(false);
            window = position;
            available = length;
        }

        public void Dispose() => buffer.Dispose();
    }
}
