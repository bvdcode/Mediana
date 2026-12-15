// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Execution;
using static Mediana.Tests.PlaybackTestData;

namespace Mediana.Tests
{
    public class PlaybackTimingTests
    {
        [Fact]
        public async Task RuntimeAudioLeadAndLoopChangesKeepEveryPictureAndSample()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await Engine.OpenPlaybackAsync(source);
            TimeSpan duration = player.Duration!.Value;
            await player.AdvanceAsync(TimeSpan.Zero, Unexpected);
            long prepared = player.AllocatedBufferBytes;
            source.Reads.Clear();
            player.Loop = true;
            player.AudioLead = TimeSpan.FromMilliseconds(80);
            Assert.Empty(source.Reads);
            Assert.Equal(prepared, player.AllocatedBufferBytes);
            Assert.Throws<ArgumentOutOfRangeException>(() => player.AudioLead = TimeSpan.MinValue);
            Assert.Equal(TimeSpan.FromMilliseconds(80), player.AudioLead);
            int samples = 0;
            int pictures = 0;
            await player.AdvanceAsync(TimeSpan.Zero, Count);
            Assert.Equal(4 * 1152, samples);
            Assert.Equal(0, pictures);
            player.AudioLead = TimeSpan.FromMilliseconds(-100);
            TimeSpan delayed = player.Duration!.Value;
            Assert.True(delayed > duration);
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(150), Count);
            Assert.Equal(4 * 1152, samples);
            Assert.True(pictures > 0);
            await player.AdvanceAsync(delayed - player.Position, Count);
            Assert.Equal(1, player.LoopCount);
            Assert.Equal(TimeSpan.Zero, player.Position);
            Assert.Equal(30, pictures);
            Assert.Equal(46 * 1152, samples);
            player.Loop = false;
            player.AudioLead = TimeSpan.Zero;
            Assert.Equal(duration, player.Duration);
            await player.AdvanceAsync(duration, Count);
            Assert.True(player.HasEnded);
            Assert.Equal(1, player.LoopCount);
            Assert.Equal(60, pictures);
            Assert.Equal(92 * 1152, samples);
            await player.DisposeAsync();
            Assert.Throws<ObjectDisposedException>(() => player.AudioLead = TimeSpan.Zero);
            Assert.Throws<ObjectDisposedException>(() => player.Loop = true);

            ValueTask Count(DecodedMediaFrame frame, CancellationToken token)
            {
                if (samples == 0)
                {
                    Assert.Throws<InvalidOperationException>(() => player.AudioLead = TimeSpan.Zero);
                    Assert.Throws<InvalidOperationException>(() => player.Loop = false);
                }
                if (frame.Audio is AudioFrame audio)
                {
                    samples += audio.SamplesPerChannel;
                }
                else
                {
                    pictures++;
                }
                return ValueTask.CompletedTask;
            }
        }

        [Fact]
        public async Task DelayedAudioWaitsForTheCallbackAndTheFinalSample()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            TimeSpan delay = TimeSpan.FromMilliseconds(150);
            await using PlaybackSession player = await Engine.OpenPlaybackAsync(source,
                new() { EnableVideo = false, AudioLead = -delay });
            TimeSpan duration = player.Duration!.Value;
            await player.AdvanceAsync(delay, Unexpected);
            int samples = 0;
            await player.AdvanceAsync(duration - delay - TimeSpan.FromTicks(1), (frame, _) =>
            {
                if (samples == 0)
                {
                    Assert.Equal(player.Origin, frame.Audio!.Timestamp);
                }
                samples += frame.Audio!.SamplesPerChannel;
                return ValueTask.CompletedTask;
            });
            Assert.Equal(46 * 1152, samples);
            Assert.False(player.HasEnded);
            await player.AdvanceAsync(TimeSpan.FromTicks(1), Unexpected);
            Assert.True(player.HasEnded);
            Assert.Equal(duration, player.Position);
        }
    }
}
