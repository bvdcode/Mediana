// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Ogg
{
    internal class OggFlacHeaders : OggAudioHeaders
    {
        private const int SignatureOffset = 9;
        private const int StreamInfoOffset = 17;
        private const int MetadataHeaderBytes = 4;
        private const byte LastBlock = 0x80;
        private const byte BlockTypeMask = 0x7f;
        private const int CommentBlockType = 4;
        private FlacConfiguration? configuration;
        private byte[] streamInfo = [];
        private readonly int followingHeaderCount;
        private readonly bool unversioned;

        public OggFlacHeaders()
        {
            unversioned = true;
        }

        public OggFlacHeaders(ReadOnlySpan<byte> first)
        {
            if (first.Length != StreamInfoOffset + FlacConfiguration.StreamInfoBytes ||
                !first.Slice(SignatureOffset, 4).SequenceEqual("fLaC"u8))
            {
                throw new InvalidDataException("The Ogg FLAC identification packet is invalid.");
            }
            if (first[5] != 1 || first[6] != 0)
            {
                throw new NotSupportedException("The Ogg FLAC mapping version is not supported.");
            }
            ReadOnlySpan<byte> metadata = first[(SignatureOffset + 4)..];
            if (metadata[0] != 0 || ReadMetadataLength(metadata) != FlacConfiguration.StreamInfoBytes)
            {
                throw new InvalidDataException("The Ogg FLAC identification packet must contain a STREAMINFO block followed by more metadata.");
            }
            followingHeaderCount = BinaryPrimitives.ReadUInt16BigEndian(first[7..]);
            ReadStreamInfo(first[StreamInfoOffset..]);
        }

        private FlacConfiguration StreamInfo => configuration ??
            throw new InvalidDataException("The Ogg FLAC stream has no STREAMINFO metadata.");

        public override string CodecId => FlacConfiguration.CodecId;
        public override EncodedStreamFormat Format => StreamFormats.FlacFrame;
        public override int SampleRate => StreamInfo.SampleRate;
        public override int ChannelCount => StreamInfo.ChannelCount;
        public override string[] GetChannelOrder() => StreamInfo.GetDefaultChannelOrder();
        public override int? BitsPerSample => StreamInfo.BitsPerSample;
        public override bool TrimsFinalPage => false;
        public override bool RequiresSeparateAudioPage => !unversioned;
        public override int PreSkip => 0;
        public override int SeekPreroll => 0;
        public override int MinimumSeekPackets => 0;
        public override bool FirstPacketIsPreroll => false;
        public override bool AllowNegativeOrigin => false;
        public override int InitialLead(int firstPacketSamples) => 0;
        public override ReadOnlyMemory<byte> Configuration => streamInfo;

        public override bool ReadHeader(OggPacket packet, CancellationToken token)
        {
            ReadOnlySpan<byte> block = packet.Data.Span;
            if (block.Length < MetadataHeaderBytes || ReadMetadataLength(block) != block.Length - MetadataHeaderBytes)
            {
                throw new InvalidDataException("An Ogg FLAC header packet must contain exactly one complete metadata block.");
            }
            bool isLast = (block[0] & LastBlock) != 0;
            if (followingHeaderCount != 0 && isLast != (packet.PacketIndex == followingHeaderCount))
            {
                throw new InvalidDataException("The Ogg FLAC metadata terminator differs from the declared header count.");
            }
            int type = block[0] & BlockTypeMask;
            if (configuration is null)
            {
                if (type != 0)
                {
                    throw new InvalidDataException("The first unversioned Ogg FLAC metadata packet must contain STREAMINFO.");
                }
                ReadStreamInfo(block[MetadataHeaderBytes..]);
                return isLast;
            }
            if (type is 0 or BlockTypeMask)
            {
                throw new InvalidDataException("An Ogg FLAC metadata packet has a duplicate STREAMINFO or a forbidden block type.");
            }
            if (type == CommentBlockType)
            {
                ReadComments(block[MetadataHeaderBytes..], token);
            }
            return isLast;
        }

        public override int ReadSamples(ReadOnlySpan<byte> packet)
        {
            if (!FlacFrameHeader.TryRead(packet, StreamInfo, out FlacFrameHeader frame) ||
                packet.Length - frame.ByteLength < 3)
            {
                throw new InvalidDataException("The Ogg FLAC audio packet is missing its frame header or payload.");
            }
            return frame.BlockSize;
        }

        public override void AddMetadata(List<MediaProperty> properties)
        {
            FlacConfiguration configuration = StreamInfo;
            properties.AddRange([new(CodecId, "BitsPerSample", configuration.BitsPerSample),
                new(CodecId, "MinimumBlockSize", configuration.MinimumBlockSize),
                new(CodecId, "MaximumBlockSize", configuration.MaximumBlockSize),
                new(CodecId, "MinimumFrameBytes", configuration.MinimumFrameBytes),
                new(CodecId, "MaximumFrameBytes", configuration.MaximumFrameBytes),
                new(CodecId, "TotalSamples", configuration.TotalSamples),
                new(CodecId, "Md5", MediaPropertyValue.FromBytes(configuration.Md5.Span))]);
            if (unversioned) { properties.Add(new MediaProperty(CodecId, "OggMapping", "Unversioned")); }
        }

        private void ReadStreamInfo(ReadOnlySpan<byte> payload)
        {
            configuration = FlacConfiguration.ReadStreamInfo(payload);
            streamInfo = payload.ToArray();
        }

        private void ReadComments(ReadOnlySpan<byte> data, CancellationToken token)
        {
            if (Comments is not null)
            {
                throw new InvalidDataException("An Ogg FLAC stream can contain only one Vorbis comment block.");
            }
            VorbisComments comments = VorbisComments.Read(data, out int consumed, cancellationToken: token);
            if (consumed != data.Length)
            {
                throw new InvalidDataException("The FLAC comment block contains unexpected trailing bytes.");
            }
            foreach (MediaTag tag in comments.Tags)
            {
                token.ThrowIfCancellationRequested();
                foreach (string value in tag.Values)
                {
                    StreamInfo.ValidateChannelMaskComment(tag.Name, value);
                }
            }
            Comments = comments;
        }

        private static int ReadMetadataLength(ReadOnlySpan<byte> block) => block[1] << 16 | block[2] << 8 | block[3];
    }
}
