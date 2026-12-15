// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaMuxVideo : MatroskaMuxTrack
    {
        private readonly VideoDimensions dimensions;
        private readonly SampleAspectRatio? sampleAspect;
        private readonly VideoColorDescription? description;
        private readonly VideoColorInfo sourceColor;
        private readonly int? bitDepth;
        private readonly long? defaultDuration;
        private readonly bool hasAlpha;
        private long lastVisible = -1;
        internal bool HasKnownEnd { get; private set; }

        internal MatroskaMuxVideo(int number, string codec, EncodedStreamInfo stream, ReadOnlyMemory<byte> configuration)
            : base(number, codec, configuration)
        {
            if (stream.VideoFormat is { ScanMode: not VideoScanMode.Progressive } ||
                stream.DisplayMatrix is VideoDisplayMatrix display && display != VideoDisplayMatrix.Identity)
            {
                throw new NotSupportedException("Matroska video output requires progressive pictures without a display transform.");
            }
            dimensions = stream.VideoDimensions ?? throw new NotSupportedException("Matroska video output requires opening picture dimensions.");
            if (stream.DefaultFrameDuration is MediaDuration period)
            {
                defaultDuration = Nanoseconds(period);
                if (defaultDuration == 0) { throw new InvalidDataException("The declared frame interval is shorter than one nanosecond."); }
            }
            hasAlpha = stream.Format == StreamFormats.Vp8WithAlpha || stream.Format == StreamFormats.Vp9WithAlpha;
            VideoFormat? format = stream.VideoFormat;
            sampleAspect = stream.AspectRatioDescription?.Resolve(format?.SampleAspectRatio) ?? format?.SampleAspectRatio;
            sourceColor = format?.Color ?? new();
            description = stream.ColorDescription ?? format?.ColorDescription;
            bitDepth = (format?.PixelFormat as PlanarVideoPixelFormat)?.BitDepth;
        }

        internal override MatroskaMuxFrame Describe(MediaPacket packet, long start, TimeBase clock)
        {
            (bool key, bool visible) = Inspect(packet, packet.Data.Span);
            int alphaIndex = GetAlphaIndex(packet);
            if (alphaIndex >= 0)
            {
                (bool alphaKey, bool alphaVisible) = Inspect(packet, packet.GetSideData(alphaIndex).Data.Span);
                if (visible != alphaVisible) { throw new InvalidDataException("Color and alpha visibility must agree."); }
                key &= alphaKey;
            }
            else if (hasAlpha && visible)
            {
                throw new InvalidDataException("A visible picture in an alpha track requires an encoded alpha plane.");
            }
            if (LastTimestamp < 0 && !key)
            {
                throw new InvalidDataException("The first video packet must be a random access picture.");
            }
            long timestamp = Ticks(packet.StoredPresentationNanoseconds ?? start, clock);
            if (start < 0 || timestamp < LastTimestamp || visible && timestamp <= lastVisible)
            {
                throw new InvalidDataException("Matroska requires increasing timestamps for displayed pictures.");
            }
            long duration = 0;
            long end = start;
            if (visible)
            {
                long? period = packet.Duration is MediaDuration interval ? Nanoseconds(interval) : defaultDuration;
                if (period is long length)
                {
                    end = checked(start + length);
                    if (length != defaultDuration || alphaIndex >= 0)
                    {
                        duration = Ticks(end, clock) - Ticks(start, clock);
                        if (duration <= 0) { throw new InvalidDataException("The picture duration is too short for the output clock."); }
                    }
                }
                lastVisible = timestamp;
                HasKnownEnd = period is not null;
            }
            if (!visible && alphaIndex >= 0 && defaultDuration is not null)
            {
                throw new NotSupportedException("An invisible alpha block cannot declare a default presentation duration.");
            }
            return new(Number, timestamp, duration, end, key, !visible, AlphaIndex: alphaIndex);
        }

        private static long Nanoseconds(MediaDuration interval) => new MediaTimestamp(interval.Value, interval.TimeBase)
            .Rescale(MatroskaTrackClock.TimeBase, TimestampRounding.NearestEven).Value;

        private int GetAlphaIndex(MediaPacket packet)
        {
            int index = -1;
            for (int i = 0; i < packet.SideDataCount; i++)
            {
                MediaPacketSideDataView side = packet.GetSideData(i);
                bool alpha = side.Kind == EncodedAlphaPlane.Kind || MatroskaBlockAdditional.TryGetId(side.Kind, out ulong id) && id == 1;
                if (!hasAlpha || !alpha)
                {
                    throw new NotSupportedException("The Matroska video writer cannot represent this packet's side data.");
                }
                if (index >= 0 && !packet.GetSideData(index).Data.Span.SequenceEqual(side.Data.Span))
                {
                    throw new InvalidDataException("The native and codec alpha payloads disagree.");
                }
                index = i;
            }
            return index;
        }

        private (bool Key, bool Visible) Inspect(MediaPacket packet, ReadOnlySpan<byte> data)
        {
            switch (Codec)
            {
                case MatroskaStreamFormats.Ffv1CodecId:
                    if (packet.IsKeyFrame is not true || packet.DecodeTime is MediaTimestamp decode && decode != packet.PresentationTime ||
                        packet.Duration is not { Value: > 0 })
                    {
                        throw new InvalidDataException("Matroska FFV1 requires independent pictures with positive durations.");
                    }
                    return (true, true);
                case "V_VP8":
                    Vp8FrameTag tag = Vp8FrameTag.Read(data, data.Length);
                    return (tag.KeyFrame, tag.ShowFrame);
                case "V_VP9":
                    Span<Range> members = stackalloc Range[Vp9SuperframeIndex.MaximumFrames];
                    int count = Vp9SuperframeIndex.Read(data, data.Length, members);
                    bool visible = Vp9FramePrefix.Read(data[members[0]], out bool key).ShowFrame;
                    for (int i = 1; i < count; i++)
                    {
                        if (!Vp9FramePrefix.Read(data[members[i]]).ShowFrame) { continue; }
                        if (visible) { throw new NotSupportedException("A VP9 packet cannot present multiple pictures with one timestamp."); }
                        visible = true;
                    }
                    return (key, visible);
                case "V_AV1":
                    return (packet.IsKeyFrame ?? throw new InvalidDataException("AV1 output requires a sync indication."), true);
                default:
                    throw new InvalidOperationException("Unknown Matroska video mapping.");
            }
        }

        internal override void WriteSettings(EbmlOutput ebml, bool webm)
        {
            if (defaultDuration is long period) { ebml.WriteUnsigned(0x23E383, (ulong)period); }
            if (hasAlpha) { ebml.WriteUnsigned(0x55EE, 1); } // MaxBlockAdditionID.
            int video = ebml.BeginMaster(0xE0);
            if (hasAlpha) { ebml.WriteUnsigned(0x53C0, 1); } // AlphaMode.
            ebml.WriteUnsigned(0x9A, 2); // Progressive.
            ebml.WriteUnsigned(0xB0, (ulong)dimensions.Width);
            ebml.WriteUnsigned(0xBA, (ulong)dimensions.Height);
            if (sampleAspect is SampleAspectRatio aspect && aspect != SampleAspectRatio.Square)
            {
                ulong width = (ulong)dimensions.Width * (uint)aspect.Numerator;
                ulong height = (ulong)dimensions.Height * (uint)aspect.Denominator;
                ulong divisor = (ulong)BigInteger.GreatestCommonDivisor(width, height);
                width /= divisor;
                height /= divisor;
                if (webm)
                {
                    ulong factor = Math.Max(((ulong)dimensions.Width + width - 1) / width, ((ulong)dimensions.Height + height - 1) / height);
                    width = checked(width * factor);
                    height = checked(height * factor);
                }
                else { ebml.WriteUnsigned(0x54B2, 3); }
                ebml.WriteUnsigned(0x54B0, width);
                ebml.WriteUnsigned(0x54BA, height);
            }
            WriteColour(ebml);
            ebml.EndMaster(video);
        }

        private void WriteColour(EbmlOutput ebml)
        {
            VideoColorInfo color = description?.Resolve(sourceColor) ?? sourceColor;
            CicpColorDescription components = new(CicpColorimetry.GetPrimariesCode(color.Primaries),
                CicpColorimetry.GetTransferCode(color.Transfer), CicpColorimetry.GetMatrixCode(color.Matrix),
                color.Range switch
                {
                    ColorRange.Unspecified => null,
                    ColorRange.Limited => false,
                    ColorRange.Full => true,
                    _ => throw new ArgumentOutOfRangeException(nameof(color))
                });
            components = description?.ResolveCicp(components) ?? components;
            (ulong horizontal, ulong vertical) = color.ChromaLocation switch
            {
                ChromaLocation.Unspecified => (0UL, 0UL),
                ChromaLocation.Left => (1UL, 2UL),
                ChromaLocation.Center => (2UL, 2UL),
                ChromaLocation.TopLeft => (1UL, 1UL),
                ChromaLocation.Top => (2UL, 1UL),
                ChromaLocation.BottomLeft or ChromaLocation.Bottom => throw new NotSupportedException("Matroska cannot represent bottom-aligned chroma siting."),
                _ => throw new ArgumentOutOfRangeException(nameof(color))
            };
            int master = ebml.BeginMaster(0x55B0);
            ebml.WriteUnsigned(0x55B1, checked((ulong)components.Matrix));
            if (bitDepth is int depth)
            {
                ebml.WriteUnsigned(0x55B2, (ulong)depth);
            }
            if (horizontal != 0)
            {
                ebml.WriteUnsigned(0x55B7, horizontal);
                ebml.WriteUnsigned(0x55B8, vertical);
            }
            if (components.FullRange is bool full)
            {
                ebml.WriteUnsigned(0x55B9, full ? 2UL : 1UL);
            }
            ebml.WriteUnsigned(0x55BA, checked((ulong)components.Transfer));
            ebml.WriteUnsigned(0x55BB, checked((ulong)components.Primaries));
            ebml.EndMaster(master);
        }
    }
}
