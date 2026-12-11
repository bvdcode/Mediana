// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.IO;

namespace Mediana.Codecs.Hevc
{
    /// <summary>
    /// Owns the arithmetic engine and adaptive contexts of one I/P/B slice decoding substream.
    /// </summary>
    internal class HevcCabacReader
    {
        private CabacDecoder decoder;
        private CabacContext[]? wavefrontContexts;
        private HevcRiceStatistics riceStatistics;
        private HevcRiceStatistics wavefrontRiceStatistics;
        private bool hasWavefrontContexts;
        private readonly CabacContext[] contexts;
        private readonly ReadOnlyMemory<int> offsets;
        private readonly int initializationType;

        public HevcCabacReader(BitReader reader, int sliceQp, int initializationType = 0)
        {
            this.initializationType = initializationType;
            offsets = HevcCabacInitialization.GetOffsets(initializationType);
            contexts = new CabacContext[offsets.Span[^1]];
            decoder = new CabacDecoder(reader);
            HevcCabacInitialization.Initialize(contexts, initializationType, sliceQp);
        }

        public void StoreWavefrontContexts()
        {
            wavefrontContexts ??= new CabacContext[contexts.Length];
            contexts.CopyTo(wavefrontContexts, 0);
            wavefrontRiceStatistics = riceStatistics;
            hasWavefrontContexts = true;
        }

        public void StartTile(BitReader reader, int sliceQp)
        {
            decoder = new CabacDecoder(reader);
            HevcCabacInitialization.Initialize(contexts, initializationType, sliceQp);
            riceStatistics = default;
            hasWavefrontContexts = false;
        }

        public void StartWavefrontRow(BitReader reader, int sliceQp)
        {
            decoder = new CabacDecoder(reader);
            if (!hasWavefrontContexts)
            {
                HevcCabacInitialization.Initialize(contexts, initializationType, sliceQp);
                riceStatistics = default;
            }
            else
            {
                wavefrontContexts!.CopyTo(contexts, 0);
                riceStatistics = wavefrontRiceStatistics;
            }
        }

        public void ContinueSlice(BitReader reader)
        {
            decoder = new CabacDecoder(reader);
        }

        public void CopyWavefrontContexts(HevcCabacReader previous)
        {
            if (initializationType != previous.initializationType) { throw new InvalidOperationException("HEVC WPP rows must use the same context initialization."); }
            if (!previous.hasWavefrontContexts) { throw new InvalidOperationException("The preceding WPP row has not stored its contexts."); }
            CabacContext[] snapshot = previous.wavefrontContexts ??
                throw new InvalidOperationException("The preceding WPP row has not stored its contexts.");
            snapshot.CopyTo(contexts, 0);
            riceStatistics = previous.wavefrontRiceStatistics;
        }

        public bool Read(CabacElement element, int index = 0)
        {
            ReadOnlySpan<int> groups = offsets.Span;
            int group = (int)element, start = groups[group];
            return decoder.ReadBin(ref contexts.AsSpan(start, groups[group + 1] - start)[index]);
        }

        public void AlignBypass() => decoder.AlignBypass();
        public bool Bypass() => decoder.ReadBypass();
        public int Bits(int count) => unchecked((int)decoder.ReadBypassBits(count));
        public bool Termination() => decoder.ReadTermination();
        public BitReader BeginPcm() => decoder.BeginPcm();
        public void RestartAfterPcm() => decoder.RestartAfterPcm();

        public int ReadCrossComponentScale(int component)
        {
            int chroma = component - 1;
            int magnitude = 0;
            while (magnitude < 4 && Read(CabacElement.CrossComponentScaleMagnitude, 4 * chroma + magnitude))
            {
                magnitude++;
            }
            if (magnitude == 0) { return 0; }

            int scale = 1 << (magnitude - 1);
            return Read(CabacElement.CrossComponentScaleSign, chroma) ? -scale : scale;
        }

        public int Unary(int maximum)
        {
            int value = 0;
            while ((value < maximum) && Bypass())
            {
                value++;
            }
            return value;
        }

        public int ExpGolomb(int order)
        {
            int value = 0;
            while (Bypass())
            {
                if (order >= 16)
                {
                    throw new InvalidDataException("CABAC Exp-Golomb value exceeds coefficient precision.");
                }
                value += 1 << order++;
            }

            return value + Bits(order);
        }

        public int RemainingLevel(int rice, int extendedLog2Range = 0)
        {
            int maximumRice = extendedLog2Range == 0 ? 15 : extendedLog2Range;
            if (rice < 0 || rice > maximumRice)
            {
                throw new ArgumentOutOfRangeException(nameof(rice));
            }
            int prefix = Unary(4);
            if (prefix == 4)
            {
                if (extendedLog2Range == 0) { return (4 << rice) + ExpGolomb(rice + 1); }
                return ExtendedRemainingLevel(rice, extendedLog2Range);
            }
            return (prefix << rice) + Bits(rice);
        }

        private int ExtendedRemainingLevel(int rice, int log2Range)
        {
            int maximumExtension = 28 - log2Range;
            int extension = Unary(maximumExtension);
            int order = rice + 1;
            int escapeLength = extension == maximumExtension ? log2Range : extension + order;
            long value = (4L << rice) + (((1L << extension) - 1) << order) + Bits(escapeLength);
            if (value > (1 << log2Range))
            {
                throw new InvalidDataException("HEVC extended coefficient remainder exceeds the signalled transform range.");
            }
            return (int)value;
        }

        public int InitialRiceParameter(int coefficientClass) => riceStatistics[coefficientClass] >> 2;

        public void UpdateRiceStatistic(int coefficientClass, int remaining)
        {
            ref int statistic = ref riceStatistics[coefficientClass];
            int threshold = 1 << (statistic >> 2);
            if (remaining >= 3 * threshold) { statistic++; }
            else if (statistic > 0 && 2 * remaining < threshold) { statistic--; }
        }

        public int QpDelta(int depthOffset)
        {
            int magnitude = 0;
            while ((magnitude < 5) && Read(CabacElement.QpDelta, magnitude == 0 ? 0 : 1))
            {
                magnitude++;
            }
            if (magnitude == 5)
            {
                magnitude += ExpGolomb(0);
            }
            int limit = 26 + (depthOffset / 2);
            int delta = (magnitude != 0) && Bypass() ? -magnitude : magnitude;
            if (delta < -limit || delta >= limit)
            {
                throw new InvalidDataException("Luma QP delta exceeds the supported range.");
            }
            return delta;
        }
    }
}
