// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8MotionWriter
    {
        internal static void Write(Vp8BooleanWriter writer, Vp8MotionVector motion, Vp8MotionContext context, ReadOnlySpan<byte> probabilities)
        {
            writer.Write(false, Vp8FrameWriter.LastProbability);
            writer.Write(motion != default, probabilities[0]);
            if (motion == default)
            {
                return;
            }
            writer.Write(motion != context.Nearest, probabilities[1]);
            if (motion == context.Nearest)
            {
                return;
            }
            writer.Write(motion != context.Near, probabilities[2]);
            if (motion == context.Near)
            {
                return;
            }
            writer.Write(false, probabilities[3]);
            Vp8MotionVector delta = motion.Add(context.Best.Negate());
            Component(writer, delta.Y, Vp8CodingState.DefaultMotion[..19]);
            Component(writer, delta.X, Vp8CodingState.DefaultMotion[19..]);
        }

        private static void Component(Vp8BooleanWriter writer, int delta, ReadOnlySpan<byte> probabilities)
        {
            int magnitude = Math.Abs(delta) >> 1;
            writer.Write(magnitude >= 8, probabilities[0]);
            if (magnitude < 8)
            {
                int branch = magnitude < 4 ? 3 : 6;
                writer.Write(magnitude >= 4, probabilities[2]);
                writer.Write((magnitude & 2) != 0, probabilities[branch]);
                writer.Write((magnitude & 1) != 0, probabilities[branch + 1 + ((magnitude >> 1) & 1)]);
            }
            else
            {
                for (int bit = 0; bit < 3; bit++)
                {
                    writer.Write((magnitude & (1 << bit)) != 0, probabilities[9 + bit]);
                }
                for (int bit = 9; bit > 3; bit--)
                {
                    writer.Write((magnitude & (1 << bit)) != 0, probabilities[9 + bit]);
                }
                if (magnitude >= 16)
                {
                    writer.Write((magnitude & 8) != 0, probabilities[12]);
                }
            }
            if (magnitude != 0)
            {
                writer.Write(delta < 0, probabilities[1]);
            }
        }
    }
}
