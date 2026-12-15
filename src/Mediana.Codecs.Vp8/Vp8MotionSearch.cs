// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vp8
{
    internal ref struct Vp8MotionSearch
    {
        private const int VectorUnit = 8;
        private const int MaxDisplacement = 1023 / VectorUnit;
        private readonly ReadOnlySpan<byte> source;
        private readonly ReadOnlySpan<byte> reference;
        private readonly int stride;
        private readonly int height;
        private readonly int x;
        private readonly int y;
        private Vp8MotionVector best;

        internal Vp8MotionSearch(ReadOnlySpan<byte> source, ReadOnlySpan<byte> reference, int stride, int x, int y)
        {
            this.source = source[..256];
            this.reference = reference;
            this.stride = stride;
            this.height = reference.Length / stride;
            this.x = x;
            this.y = y;
            Cost = BlockDifference.Sum16x16(this.source, reference[(y * stride + x)..], stride, int.MaxValue);
        }

        internal int Cost { get; private set; }

        internal Vp8MotionVector Find(Vp8MotionContext context, int ac)
        {
            int threshold = ac * 12;
            if (Cost <= threshold)
            {
                return default;
            }
            if (context.Nearest != default)
            {
                Test(context.Nearest.X / VectorUnit, context.Nearest.Y / VectorUnit, ac);
            }
            if (context.Near != default)
            {
                Test(context.Near.X / VectorUnit, context.Near.Y / VectorUnit, ac * 2);
            }
            for (int step = 4; step > 0 && Cost > threshold; step >>= 1)
            {
                int dx = best.X / VectorUnit;
                int dy = best.Y / VectorUnit;
                int penalty = ac * 4;
                Test(dx - step, dy, penalty);
                Test(dx + step, dy, penalty);
                dx = best.X / VectorUnit;
                Test(dx, dy - step, penalty);
                Test(dx, dy + step, penalty);
            }
            return best;
        }

        private void Test(int dx, int dy, int penalty)
        {
            int px = x + dx;
            int py = y + dy;
            if (Math.Abs(dx) > MaxDisplacement || Math.Abs(dy) > MaxDisplacement ||
                (uint)px > (uint)(stride - 16) || (uint)py > (uint)(height - 16) || Cost <= penalty)
            {
                return;
            }
            int difference = BlockDifference.Sum16x16(source, reference[(py * stride + px)..], stride, Cost - penalty);
            if (difference + penalty < Cost)
            {
                Cost = difference + penalty;
                best = new(dx * VectorUnit, dy * VectorUnit);
            }
        }
    }
}
