// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;

namespace Mediana.Codecs.Vp8
{
    internal class Vp8FrameWriter : IDisposable
    {
        internal const int IntraProbability = 24;
        internal const int LastProbability = 255;
        private readonly Vp8PartitionBuffer control;
        private readonly Vp8PartitionBuffer coefficients;
        private readonly int width;
        private readonly int height;
        private readonly bool keyFrame;

        internal Vp8FrameWriter(int width, int height, bool keyFrame, MediaBufferAllocator allocator)
        {
            ValidateDimensions(width, height);
            this.width = width;
            this.height = height;
            this.keyFrame = keyFrame;
            control = new(allocator);
            coefficients = new(allocator);
            Modes = new(control);
            Tokens = new(coefficients);
        }

        internal static void ValidateDimensions(int width, int height)
        {
            if (width >= 1 << 14 || height >= 1 << 14)
            {
                throw new NotSupportedException("VP8 dimensions cannot exceed 16383 pixels per axis.");
            }
        }

        internal Vp8BooleanWriter Modes { get; }
        internal Vp8BooleanWriter Tokens { get; }
        private int HeaderSize => keyFrame ? 10 : 3;
        internal int Length => checked(HeaderSize + control.Length + coefficients.Length);

        internal void Begin(int quantizer, byte? skipProbability = null)
        {
            if (keyFrame)
            {
                Modes.Literal(0, 2);
            }
            Modes.Literal(0, 2);
            Modes.Literal(0, 6);
            Modes.Literal(0, 3);
            Modes.Write(false);
            Modes.Literal(0, 2);
            Modes.Literal(quantizer, 7);
            Modes.Literal(0, 5);
            if (!keyFrame)
            {
                Modes.Literal(0, 8);
            }
            Modes.Write(false);
            if (!keyFrame)
            {
                Modes.Write(true);
            }
            foreach (byte probability in Vp8ProbabilityTables.CoefficientUpdates)
            {
                Modes.Write(false, probability);
            }
            Modes.Write(skipProbability.HasValue);
            if (skipProbability is byte probabilityOfResidual)
            {
                Modes.Literal(probabilityOfResidual, 8);
            }
            if (!keyFrame)
            {
                Modes.Literal(IntraProbability, 8);
                Modes.Literal(LastProbability, 8);
                Modes.Literal(128, 8);
                Modes.Literal(0, 2);
                foreach (byte probability in Vp8CodingState.MotionUpdates)
                {
                    Modes.Write(false, probability);
                }
            }
        }

        internal void Finish()
        {
            Modes.Finish();
            Tokens.Finish();
            if (control.Length >= 1 << 19)
            {
                throw new NotSupportedException("VP8 control partition exceeds its 19-bit size field.");
            }
        }

        internal void CopyTo(Span<byte> output)
        {
            int tag = (control.Length << 5) | 16 | (keyFrame ? 0 : 1);
            output[0] = (byte)tag;
            output[1] = (byte)(tag >> 8);
            output[2] = (byte)(tag >> 16);
            if (keyFrame)
            {
                output[3] = 0x9d;
                output[4] = 0x01;
                output[5] = 0x2a;
                BinaryPrimitives.WriteUInt16LittleEndian(output[6..], (ushort)width);
                BinaryPrimitives.WriteUInt16LittleEndian(output[8..], (ushort)height);
            }
            control.CopyTo(output[HeaderSize..]);
            coefficients.CopyTo(output[(HeaderSize + control.Length)..]);
        }

        public void Dispose()
        {
            control.Dispose();
            coefficients.Dispose();
        }
    }
}
