// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.G726
{
    internal class G726Adpcm(int codeBits)
    {
        private const int MinimumScale = 544;
        private const int MaximumScale = 5120;
        private readonly G726Mode mode = G726Mode.FromBits(codeBits);
        private G726Predictor predictor = new();
        private int fastScale = MinimumScale;
        private int slowScale = MinimumScale << 6;
        private int speed;
        private int shortAverage;
        private int longAverage;
        private bool tone;

        public short Decode(int code)
        {
            int prediction = predictor.Predict(out int zeroPrediction);
            int scale = GetScale();
            int reconstructed = Reconstruct(code, prediction, zeroPrediction, scale);
            return (short)(Math.Clamp(reconstructed, -8192, 8191) << 2);
        }

        public int Encode(short sample)
        {
            int prediction = predictor.Predict(out int zeroPrediction);
            int scale = GetScale();
            int difference = (sample >> 2) - prediction;
            int sign = difference >> 31;
            int magnitude = Math.Abs(difference);
            int exponent = 32 - BitOperations.LeadingZeroCount((uint)(magnitude >> 1));
            int logDifference = (exponent << 7) + (((magnitude << 7) >> exponent) & 127);
            int code = mode.Quantize(logDifference - (scale >> 2), sign);
            _ = Reconstruct(code, prediction, zeroPrediction, scale);
            return code;
        }

        public void Reset()
        {
            predictor = new();
            fastScale = MinimumScale;
            slowScale = MinimumScale << 6;
            speed = shortAverage = longAverage = 0;
            tone = false;
        }

        private int GetScale()
        {
            int slow = slowScale >> 6;
            return speed >= 256 ? fastScale : slow + ((fastScale - slow) * (speed >> 2) / 64);
        }

        private int Reconstruct(int code, int prediction, int zeroPrediction, int scale)
        {
            int sign = -(code / mode.SignBit);
            G726Level level = mode.GetLevel(code, sign);
            int logarithm = level.LogDifference + (scale >> 2);
            int difference = logarithm < 0 ? 0 : ((128 + (logarithm & 127)) << 7) >> (14 - (logarithm >> 7));
            int reconstructed = unchecked((short)(prediction + G726Predictor.ApplySign(difference, sign)));
            bool transition = tone && IsTransition(difference);

            fastScale = Math.Clamp(level.ScaleUpdate + scale - ((scale + 31) >> 5), MinimumScale, MaximumScale);
            slowScale += fastScale - ((slowScale + 63) >> 6);
            tone = predictor.Adapt(reconstructed, difference, sign, zeroPrediction, mode.ZeroLeak, transition);

            int activity = level.SpeedUpdate << 9;
            shortAverage += (activity - shortAverage) >> 5;
            longAverage += ((activity << 2) - longAverage) >> 7;
            bool fastAdaptation = scale < 1536 || tone || Math.Abs((shortAverage << 2) - longAverage) >= (longAverage >> 3);
            speed = transition ? 256 : speed + (((fastAdaptation ? 512 : 0) - speed) >> 4);
            return reconstructed;
        }

        private bool IsTransition(int difference)
        {
            int exponent = slowScale >> 15;
            int threshold = exponent > 9 ? 31 << 10 : (32 + ((slowScale >> 10) & 31)) << exponent;
            return difference > (threshold * 3) >> 2;
        }
    }
}
