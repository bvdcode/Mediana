// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.IO;

namespace Mediana.Codecs.Hevc
{
    /// <summary>
    /// Decodes one slice's arithmetic bins according to HEVC section 9.3.4.3.
    /// </summary>
    /// <remarks>
    /// The range is normalized to 256..510 before a decision. The offset is nonnegative
    /// and smaller than the range. Both registers and all context updates belong to this
    /// decoding worker; no state is shared between slices or callers.
    /// </remarks>
    internal class CabacDecoder
    {
        private readonly BitReader reader;
        private int range;
        private int offset;
        private bool terminated;

        public CabacDecoder(BitReader reader)
        {
            this.reader = reader;
            InitializeEngine();
        }

        private void InitializeEngine()
        {
            if (!reader.ByteAligned())
            {
                throw new InvalidDataException("CABAC must start on a byte boundary.");
            }

            range = 510;
            offset = reader.Read(9);
            if (offset >= range)
            {
                throw new InvalidDataException("Invalid initial CABAC offset.");
            }
            terminated = false;
        }

        internal int Range => range;
        internal int Offset => offset;

        public bool ReadBin(ref CabacContext context)
        {
            EnsureActive();
            int lpsRange = CabacTables.LpsRange(context.State, range);
            range -= lpsRange;
            bool value = context.MostProbableSymbol;
            if (offset >= range)
            {
                offset -= range;
                range = lpsRange;
                value = !value;
                context = context.NextLeastProbable();
            }
            else
            {
                context = context.NextMostProbable();
            }

            Normalize();
            return value;
        }

        public bool ReadBypass()
        {
            EnsureActive();
            offset = (offset << 1) | reader.ReadBit();
            bool value = offset >= range;
            if (value)
            {
                offset -= range;
            }
            return value;
        }

        public void AlignBypass()
        {
            EnsureActive();
            if (offset >= 256)
            {
                throw new InvalidDataException("CABAC offset exceeds the aligned bypass range.");
            }
            range = 256;
        }

        public uint ReadBypassBits(int count)
        {
            if ((count < 0) || (count > 32))
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }
            uint value = 0;
            for (int i = 0; i < count; i++)
            {
                value = (value << 1) | (ReadBypass() ? 1u : 0u);
            }
            return value;
        }

        public bool ReadTermination()
        {
            EnsureActive();
            range -= 2;
            if (offset >= range)
            {
                terminated = true;
                return true;
            }

            Normalize();
            return false;
        }

        public BitReader BeginPcm()
        {
            EnsureTerminated();
            while (!reader.ByteAligned())
            {
                if (reader.ReadFlag())
                {
                    throw new InvalidDataException("HEVC PCM alignment bits must be zero.");
                }
            }
            return reader;
        }

        public void RestartAfterPcm()
        {
            EnsureTerminated();
            InitializeEngine();
        }

        private void Normalize()
        {
            while (range < 256)
            {
                range <<= 1;
                offset = (offset << 1) | reader.ReadBit();
            }

            if (offset >= range)
            {
                throw new InvalidDataException("CABAC offset exceeds the normalized range.");
            }
        }

        private void EnsureActive()
        {
            if (terminated)
            {
                throw new InvalidOperationException("The CABAC slice is already terminated.");
            }
        }

        private void EnsureTerminated()
        {
            if (!terminated)
            {
                throw new InvalidOperationException("The CABAC engine must terminate before reading PCM samples.");
            }
        }
    }
}
