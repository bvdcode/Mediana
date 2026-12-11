// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Mp4
{
    internal class Mp4AlacTrackDefinition : Mp4TrackDefinition
    {
        private readonly AlacConfiguration configuration;

        public Mp4AlacTrackDefinition(EncodedStreamInfo stream, uint trackId) : base(stream, trackId, 0)
        {
            StreamFormats.Alac.Require(stream.Format);
            configuration = AlacConfiguration.Read(stream.Configuration.Span);
        }

        internal override int? AudioSampleRate => configuration.SampleRate;
        internal override void WritePresentationSize(Mp4BoxWriter writer) => writer.Zeros(8);
        internal override void WriteMediaHeader(Mp4BoxWriter writer) => WriteSoundMediaHeader(writer);

        internal override void WriteSampleEntry(Mp4BoxWriter writer)
        {
            int sample = BeginAudioSampleEntry(writer, "alac", configuration.ChannelCount, configuration.BitDepth, configuration.SampleRate);
            int description = writer.Full("alac");
            writer.Bytes(Stream.Configuration.Span);
            writer.End(description);
            writer.End(sample);
        }
    }
}
