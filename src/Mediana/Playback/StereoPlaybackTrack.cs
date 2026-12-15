// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Processing.Audio;

namespace Mediana
{
    internal class StereoPlaybackTrack(PlaybackAudioTrack left, PlaybackAudioTrack right, MediaBufferAllocator allocator)
        : IPlaybackAudio
    {
        private readonly StereoPlaybackChannel leftChannel = new(left);
        private readonly StereoPlaybackChannel rightChannel = new(right);
        private AudioFormat? format;
        private AudioSampleClock? clock;
        private long position;

        public EncodedStreamInfo Stream => left.Stream;
        public EncodedStreamInfo RightStream => right.Stream;
        public bool CanSeek => left.CanSeek && right.CanSeek;
        public MediaTimestamp? Start => (left.Start.HasValue || left.EndKnown) && (right.Start.HasValue || right.EndKnown)
            ? PlaybackClock.Earliest(left.Start, right.Start) : null;
        public MediaTimestamp? End => left.End is MediaTimestamp a && right.End is MediaTimestamp b
            ? (a.CompareTo(b) >= 0 ? a : b) : left.End ?? right.End;
        public bool EndKnown => left.EndKnown && right.EndKnown;
        public TimeSpan? Next { get; private set; }

        public async ValueTask PrepareAsync(CancellationToken token)
        {
            if (Next.HasValue)
            {
                return;
            }
            await left.PrepareAsync(token).ConfigureAwait(false);
            await right.PrepareAsync(token).ConfigureAwait(false);
            if ((leftChannel.Frame ?? rightChannel.Frame) is not AudioFrame frame)
            {
                return;
            }
            format ??= new(frame.Format.SampleRate, AudioSampleFormat.Float32, AudioStorageLayout.Interleaved,
                "front-left", "front-right");
            clock ??= new(PlaybackClock.Earliest(leftChannel.Frame?.Timestamp, rightChannel.Frame?.Timestamp),
                format.SampleRate, format.SampleRate);
            leftChannel.Locate(clock, format.SampleRate);
            rightChannel.Locate(clock, format.SampleRate);
            position = Math.Min(leftChannel.Frame is null ? long.MaxValue : leftChannel.Position,
                rightChannel.Frame is null ? long.MaxValue : rightChannel.Position);
            Next = PlaybackClock.At(clock.AtOutput(position)!.Value);
        }

        public AudioFrame Take(CancellationToken token)
        {
            if (Next is null || format is null || clock is null)
            {
                throw new InvalidOperationException("No stereo playback frame is ready.");
            }
            bool useLeft = leftChannel.Frame is not null && leftChannel.Position == position;
            bool useRight = rightChannel.Frame is not null && rightChannel.Position == position;
            int length = Math.Min(Available(leftChannel), Available(rightChannel));
            using WritableMediaBuffer storage = allocator.Allocate(format.GetBufferSize(length));
            PcmFloatConverter.Interleave(useLeft ? leftChannel.Frame : null, leftChannel.Offset, useRight ? rightChannel.Frame : null,
                rightChannel.Offset, storage.Span, token);
            if (useLeft) { leftChannel.Consume(length); }
            if (useRight) { rightChannel.Consume(length); }
            Next = null;
            using MediaBuffer buffer = storage.Publish();
            return new(format, length, buffer, clock.AtOutput(position));
        }

        private int Available(StereoPlaybackChannel channel)
        {
            if (channel.Frame is null)
            {
                return int.MaxValue;
            }
            return channel.Position == position ? channel.Remaining : (int)Math.Min(int.MaxValue, channel.Position - position);
        }

        public void Finish()
        {
            Reset();
            try { left.Finish(); }
            finally { right.Finish(); }
        }

        private void Reset()
        {
            Next = null;
            clock = null;
            leftChannel.Reset();
            rightChannel.Reset();
        }

        public async ValueTask SeekAsync(MediaTimestamp target, CancellationToken token)
        {
            Reset();
            await left.SeekAsync(target, token).ConfigureAwait(false);
            await right.SeekAsync(target, token).ConfigureAwait(false);
        }

        public void Dispose()
        {
            MediaResourceCleanup.DisposeAll([left, right]);
            GC.SuppressFinalize(this);
        }
    }
}
