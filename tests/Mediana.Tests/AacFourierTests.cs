// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.Intrinsics;
using Mediana.Codecs.Aac;

namespace Mediana.Tests
{
    public class AacFourierTests
    {
        [Fact]
        public void PairedRotationPreservesComponentOrderAndSignedZeros()
        {
            Complex[] values = [new(2.5, -3), new(-0.0, 0.0), new(0.0, -0.0), new(-1, -1)];
            foreach (Complex a in values)
            {
                foreach (Complex b in values)
                {
                    Vector256<double> input = Vector256.Create(a.Real, a.Imaginary, b.Real, b.Imaginary);
                    Complex quarterTurn = new(-a.Imaginary, a.Real);
                    Vector256<double> rotation = Vector256.Create(b.Real, b.Imaginary, quarterTurn.Real, quarterTurn.Imaginary);
                    Complex first = AacComplex.Multiply(a, b);
                    Complex second = AacComplex.Multiply(b, quarterTurn);
                    Vector256<double> actual = AacComplex.Multiply(input, rotation);
                    Assert.Equal(Vector256.Create(first.Real, first.Imaginary, second.Real, second.Imaginary).AsInt64(),
                        actual.AsInt64());
                }
            }
        }

        [Theory]
        [InlineData(32)]
        [InlineData(64)]
        [InlineData(512)]
        public void ReorderedComplexSamplesMatchDirectFourierSum(int length)
        {
            AacFourierPlan plan = new(length);
            Complex[] input = new Complex[length];
            Complex[] buffer = new Complex[length + 2];
            buffer[0] = Complex.ImaginaryOne;
            buffer[^1] = Complex.One;
            for (int i = 0; i < length; i++)
            {
                input[i] = new Complex(Math.Cos(i * 0.71), Math.Sin(i * 2.36));
                buffer[plan.Reversed[i] + 1] = input[i];
            }
            AacFourier.Transform(buffer.AsSpan(1, length), plan.Rotations, CancellationToken.None);

            Assert.Equal(Complex.ImaginaryOne, buffer[0]);
            Assert.Equal(Complex.One, buffer[^1]);
            for (int band = 0; band < length; band++)
            {
                Complex expected = Complex.Zero;
                for (int i = 0; i < length; i++)
                {
                    double phase = -Math.Tau * (i * band % length) / length;
                    expected += input[i] * Complex.FromPolarCoordinates(1, phase);
                }
                Assert.InRange(Complex.Abs(expected - buffer[band + 1]), 0, 2e-12);
            }
        }
    }
}
