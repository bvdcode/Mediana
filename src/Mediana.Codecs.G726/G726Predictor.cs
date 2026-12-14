// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.G726
{
    internal struct G726Predictor()
    {
        private const int FloatZero = 32;
        private const int FloatSign = 1 << 10;
        private const int ZeroTaps = 6;
        private const int FirstPole = 6;
        private const int SecondPole = 7;
        private G726Taps coefficients;
        private G726Taps signals = InitialSignals;
        private int residualSign1;
        private int residualSign2;

        private static G726Taps InitialSignals
        {
            get
            {
                G726Taps taps = default;
                ((Span<int>)taps).Fill(FloatZero);
                return taps;
            }
        }

        public readonly int Predict(out int zeroPrediction)
        {
            int sum;
            int zeroSum;
            if (Avx2.IsSupported)
            {
                Vector256<int> products = MultiplyTaps(coefficients, signals);
                sum = Vector256.Sum(products);
                zeroSum = sum - products.GetElement(FirstPole) - products.GetElement(SecondPole);
            }
            else
            {
                zeroSum = 0;
                for (int tap = 0; tap < ZeroTaps; tap++)
                {
                    zeroSum += Multiply(coefficients[tap], signals[tap]);
                }
                sum = zeroSum + Multiply(coefficients[FirstPole], signals[FirstPole])
                    + Multiply(coefficients[SecondPole], signals[SecondPole]);
            }
            zeroPrediction = unchecked((short)zeroSum) >> 1;
            return unchecked((short)sum) >> 1;
        }

        public bool Adapt(int reconstructed, int difference, int differenceSign, int zeroPrediction, int leak, bool transition)
        {
            int residual = unchecked((short)(ApplySign(difference, differenceSign) + zeroPrediction));
            int sign = residual >> 31;
            int nextDifference = ToFloat(difference, differenceSign);
            int nextReconstructed = ToFloat(Math.Abs(reconstructed) & 32767, reconstructed >> 31);

            if (transition)
            {
                coefficients = default;
            }
            else
            {
                int correlation = sign ^ residualSign1;
                int pole1 = coefficients[FirstPole];
                int pole2 = coefficients[SecondPole];
                int nextPole2 = pole2 - (pole2 >> 7);
                int nextPole1 = pole1 - (pole1 >> 8);
                if (residual != 0)
                {
                    int poleContribution = ApplySign(Math.Clamp(pole1, -8191, 8191), ~correlation);
                    nextPole2 += (poleContribution >> 5) + ApplySign(128, sign ^ residualSign2);
                    nextPole1 += ApplySign(192, correlation);
                }
                pole2 = Math.Clamp(nextPole2, -12288, 12288);
                int pole1Limit = 15360 - pole2;
                coefficients[FirstPole] = Math.Clamp(nextPole1, -pole1Limit, pole1Limit);
                coefficients[SecondPole] = pole2;

                int gain = difference == 0 ? 0 : 128;
                for (int tap = 0; tap < ZeroTaps; tap++)
                {
                    int coefficient = coefficients[tap];
                    int tapSign = differenceSign ^ (-(signals[tap] >> 10));
                    coefficients[tap] = unchecked((short)(coefficient - (coefficient >> leak) + ApplySign(gain, tapSign)));
                }
            }

            for (int tap = ZeroTaps - 1; tap > 0; tap--)
            {
                signals[tap] = signals[tap - 1];
            }
            signals[0] = nextDifference;
            signals[SecondPole] = signals[FirstPole];
            signals[FirstPole] = nextReconstructed;
            residualSign2 = residualSign1;
            residualSign1 = sign;
            return coefficients[SecondPole] < -11776;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> MultiplyTaps(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> signals)
        {
            Vector256<int> scaled = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(coefficients)) >> 2;
            Vector256<int> signal = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(signals));
            Vector256<int> sign = (scaled >> 31) ^ -(signal >> 10);
            Vector256<int> magnitude = Vector256.Abs(scaled) & Vector256.Create(8191);
            // Adding 1/2 leaves the exponent of a positive integer unchanged and gives zero a bit length of zero.
            Vector256<int> biased = (Vector256.ConvertToSingle(magnitude) + Vector256.Create(0.5f)).AsInt32();
            Vector256<int> exponent = (biased >>> 23) - Vector256.Create(126);
            Vector256<int> mantissa = Vector256.Max(Vector256.Create(FloatZero),
                Avx2.ShiftRightLogicalVariable((magnitude << 6).AsUInt32(), exponent.AsUInt32()).AsInt32());
            Vector256<int> product = ((mantissa * (signal & Vector256.Create(63)) + Vector256.Create(48)) >>> 4) << 7;
            Vector256<int> shift = Vector256.Create(26) - (exponent + ((signal >>> 6) & Vector256.Create(15)));
            Vector256<int> right = Avx2.ShiftRightLogicalVariable(product.AsUInt32(), shift.AsUInt32()).AsInt32();
            Vector256<int> left = Avx2.ShiftLeftLogicalVariable(product.AsUInt32(), (-shift).AsUInt32()).AsInt32();
            Vector256<int> absolute = (left | right) & Vector256.Create(32767);
            return (absolute ^ sign) - sign;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Multiply(int coefficient, int signal)
        {
            int scaled = coefficient >> 2;
            int coefficientSign = scaled >> 31;
            int magnitude = ApplySign(scaled, coefficientSign) & 8191;
            int exponent = 32 - BitOperations.LeadingZeroCount((uint)magnitude);
            int mantissa = magnitude == 0 ? FloatZero : (magnitude << 6) >> exponent;
            int product = ((mantissa * (signal & 63) + 48) >> 4) << 7;
            int shift = 26 - (exponent + ((signal >> 6) & 15));
            int productMagnitude = shift >= 0 ? product >> shift : (product << -shift) & 32767;
            return ApplySign(productMagnitude, coefficientSign ^ (-(signal >> 10)));
        }

        private static int ToFloat(int magnitude, int sign)
        {
            int exponent = 32 - BitOperations.LeadingZeroCount((uint)magnitude);
            int mantissa = magnitude == 0 ? FloatZero : (magnitude << 6) >> exponent;
            return (sign & FloatSign) | (exponent << 6) | mantissa;
        }

        internal static int ApplySign(int magnitude, int sign) => (magnitude ^ sign) - sign;
    }
}
