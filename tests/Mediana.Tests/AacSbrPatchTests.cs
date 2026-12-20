// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Aac;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Tests
{
    public class AacSbrPatchTests
    {
        [Fact]
        public void SixPatchesCoverTheHighBandsWithoutDroppingTheLastPatch()
        {
            AacSbrHeader header = new(true, 0, 8, 0, 0, true, 2, 2, 2, true, true);
            AacSbrFrequencyTables tables = new();
            tables.Update(header, 44100);
            AacSbrPatches patches = new();
            patches.Update(tables, 44100);
            Assert.Equal([8, 13, 19, 25, 31, 37, 43], patches.Borders.ToArray());
            Assert.Equal([1, 2, 3, 4, 5, 6], patches.SourceBands[37..43].ToArray());
            Assert.Equal(-1, patches.SourceBands[43]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SixPatchesRespectValidationModeDuringSeekAndDecode(bool adts)
        {
            byte[] unit = Convert.FromHexString("00C80006CDC2011810002800000000180E");
            byte[] bytes = adts ? [.. Convert.FromHexString("FFF15C40031FFC"), .. unit] : unit;
            EncodedStreamInfo stream = new(0, MediaKind.Audio, "aac", adts ? StreamFormats.AacAdts : StreamFormats.Aac,
                new TimeBase(1, 22050), AacConfiguration.Create(22050, 1).ToAudioSpecificConfig());
            MediaBufferAllocator allocator = new(1024 * 1024);
            using WritableMediaBuffer writable = allocator.Allocate(bytes.Length);
            bytes.CopyTo(writable.Memory.Span);
            using MediaBuffer buffer = writable.Publish();
            using MediaPacket packet = new(0, buffer, new MediaTimestamp(0, stream.TimeBase));
            List<string> warnings = [];
            AacDecoderFactory compatible = new(MediaValidationMode.Compatible, warnings.Add);
            Assert.True(compatible.CreateRandomAccessInspector(stream).IsRandomAccess(packet));
            using IMediaCodec<MediaPacket, AudioFrame> decoder = compatible.Create(stream, allocator);
            for (int i = 0; i < 2; i++)
            {
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                using AudioFrame frame = decoder.Receive().Value;
                Assert.Equal(44100, frame.Format.SampleRate);
                Assert.Equal(2048, frame.SamplesPerChannel);
            }
            Assert.Contains("six SBR patches", Assert.Single(warnings), StringComparison.Ordinal);
            AacDecoderFactory strict = new(MediaValidationMode.Strict);
            Assert.Throws<InvalidDataException>(() => strict.CreateRandomAccessInspector(stream).IsRandomAccess(packet));
            using IMediaCodec<MediaPacket, AudioFrame> rejecting = strict.Create(stream, allocator);
            Assert.Throws<InvalidDataException>(() => rejecting.TrySend(packet));
        }
    }
}
