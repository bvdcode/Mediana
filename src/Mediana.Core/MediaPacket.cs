// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Core
{
    /// <summary>An encoded media packet with its own lease. Packet boundaries need not equal frame boundaries.</summary>
    public class MediaPacket : IDisposable
    {
        private readonly MediaBuffer buffer;
        private readonly MediaPacketSideData[]? sideData;

        public MediaPacket(int streamIndex, MediaBuffer buffer, MediaTimestamp? presentationTime = null,
            MediaTimestamp? decodeTime = null, MediaDuration? duration = null, bool? isKeyFrame = null, IReadOnlyList<MediaPacketSideData>? sideData = null)
            : this(streamIndex, buffer, 0, null, presentationTime, decodeTime, duration, isKeyFrame, sideData)
        {
        }

        internal MediaPacket(int streamIndex, MediaBuffer buffer, int offset, int? length, MediaTimestamp? presentationTime,
            MediaTimestamp? decodeTime, MediaDuration? duration, bool? isKeyFrame, IReadOnlyList<MediaPacketSideData>? sideData)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            ArgumentNullException.ThrowIfNull(buffer);
            ValidateTiming(presentationTime, decodeTime, duration);
            StreamIndex = streamIndex;
            PresentationTime = presentationTime;
            DecodeTime = decodeTime;
            Duration = duration;
            IsKeyFrame = isKeyFrame;
            this.buffer = length is int size ? buffer.Slice(offset, size) : buffer.Retain();
            this.sideData = RetainSideData(this.buffer, sideData);
        }

        /// <summary>Transfers the written prefix directly from an exclusive producer.</summary>
        internal MediaPacket(int streamIndex, WritableMediaBuffer buffer, int payloadLength,
            MediaTimestamp presentationTime, bool isKeyFrame, MediaTimestamp? decodeTime = null, MediaDuration? duration = null)
            : this(streamIndex, buffer, payloadLength, presentationTime, isKeyFrame, decodeTime, duration, null)
        {
        }

        internal MediaPacket(int streamIndex, WritableMediaBuffer buffer, int payloadLength,
            MediaTimestamp? presentationTime, bool? isKeyFrame, MediaTimestamp? decodeTime = null, MediaDuration? duration = null,
            IReadOnlyList<MediaPacketSideData>? sideData = null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            ValidateTiming(presentationTime, decodeTime, duration);
            StreamIndex = streamIndex;
            PresentationTime = presentationTime;
            DecodeTime = decodeTime;
            Duration = duration;
            IsKeyFrame = isKeyFrame;
            this.buffer = buffer.Publish(payloadLength);
            this.sideData = RetainSideData(this.buffer, sideData);
        }

        private static void ValidateTiming(MediaTimestamp? presentationTime,
            MediaTimestamp? decodeTime, MediaDuration? duration)
        {
            presentationTime?.TimeBase.Validate();
            decodeTime?.TimeBase.Validate();
            duration?.TimeBase.Validate();
        }

        public int StreamIndex { get; }
        public MediaTimestamp? PresentationTime { get; }
        /// <summary>Original container time before cadence recovery, for copying without a second rounding step.</summary>
        internal long? StoredPresentationNanoseconds { get; init; }
        public MediaTimestamp? DecodeTime { get; }
        public MediaDuration? Duration { get; }
        /// <summary>Container sync indication, when known. This alone does not prove independent segment decoding.</summary>
        public bool? IsKeyFrame { get; }
        public ReadOnlyMemory<byte> Data => buffer.Memory;
        /// <summary>Returns an independently owned lease of the immutable payload without copying.
        /// It survives packet disposal and retains the original backing allocation and its budget.</summary>
        public MediaBuffer RetainData() => buffer.Retain();

        /// <summary>Creates an independently owned packet with replacement timing, retaining payload and all side data without copying.</summary>
        public MediaPacket RetainWithTiming(MediaTimestamp? presentationTime, MediaTimestamp? decodeTime, MediaDuration? duration) =>
            new(StreamIndex, buffer, presentationTime, decodeTime, duration, IsKeyFrame, sideData)
            {
                StoredPresentationNanoseconds = presentationTime == PresentationTime ? StoredPresentationNanoseconds : null
            };
        public int SideDataCount => sideData?.Length ?? 0;

        public MediaPacketSideDataView GetSideData(int index)
        {
            MediaPacketSideData data = GetSideDataEntry(index);
            return new(data.Kind, data.Data);
        }

        /// <summary>Returns an independently owned side-data lease without copying its backing memory.</summary>
        public MediaPacketSideData RetainSideData(int index) => GetSideDataEntry(index).Retain();

        public bool TryGetSideData(string kind, out MediaPacketSideDataView value)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(kind);
            if (sideData is not null)
            {
                foreach (MediaPacketSideData data in sideData)
                {
                    if (StringComparer.Ordinal.Equals(data.Kind, kind))
                    {
                        value = new(data.Kind, data.Data);
                        return true;
                    }
                }
            }
            value = default;
            return false;
        }
        public MediaPacket Retain() => RetainForStream(StreamIndex);

        /// <summary>Remaps a packet without copying the payload or losing its side data. The returned lease is independent.</summary>
        public MediaPacket RetainForStream(int streamIndex) =>
            new(streamIndex, buffer, PresentationTime, DecodeTime, Duration, IsKeyFrame, sideData)
            {
                StoredPresentationNanoseconds = StoredPresentationNanoseconds
            };

        /// <summary>Retains the same immutable payload and timestamps with an explicit duration, including unknown.
        /// The original packet remains independently owned and unchanged.</summary>
        public MediaPacket RetainWithDuration(MediaDuration? duration) =>
            new(StreamIndex, buffer, PresentationTime, DecodeTime, duration, IsKeyFrame, sideData)
            {
                StoredPresentationNanoseconds = StoredPresentationNanoseconds
            };
        public void Dispose()
        {
            buffer.Dispose();
            DisposeSideData(sideData);
        }

        private MediaPacketSideData GetSideDataEntry(int index)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, SideDataCount);
            return sideData![index];
        }

        private static MediaPacketSideData[]? RetainSideData(MediaBuffer payload, IReadOnlyList<MediaPacketSideData>? source)
        {
            if (source is null)
            {
                return null;
            }
            MediaPacketSideData[]? retained = null;
            bool succeeded = false;
            try
            {
                int count = source.Count;
                if (count == 0)
                {
                    succeeded = true;
                    return null;
                }
                retained = new MediaPacketSideData[count];
                for (int index = 0; index < count; index++)
                {
                    MediaPacketSideData current = source[index];
                    ArgumentNullException.ThrowIfNull(current);
                    for (int previous = 0; previous < index; previous++)
                    {
                        if (StringComparer.Ordinal.Equals(retained[previous].Kind, current.Kind))
                        {
                            throw new ArgumentException("Packet side-data kinds must be unique.", nameof(source));
                        }
                    }
                    retained[index] = current.Retain();
                }
                succeeded = true;
                return retained;
            }
            finally
            {
                if (!succeeded)
                {
                    try { DisposeSideData(retained); }
                    finally { payload.Dispose(); }
                }
            }
        }

        private static void DisposeSideData(MediaPacketSideData[]? values)
        {
            if (values is not null)
            {
                foreach (MediaPacketSideData? value in values)
                {
                    value?.Dispose();
                }
            }
        }
    }
}
