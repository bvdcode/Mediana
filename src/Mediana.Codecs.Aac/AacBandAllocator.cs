// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Aac
{
    internal ref struct AacBandAllocator
    {
        private const int CandidateSteps = 4;
        private const int ScaleCacheSlots = 8;
        private const int MaximumMoves = 32;
        private const int PairCandidates = 4;
        private const int UnmeasuredDelta = int.MinValue;
        private readonly ReadOnlySpan<double> spectrum;
        private readonly ReadOnlySpan<double> powered;
        private readonly ReadOnlySpan<double> energy;
        private readonly ReadOnlySpan<AacBandZeroThreshold> zeroThresholds;
        private readonly ReadOnlySpan<int> boundaries;
        private readonly int bandsPerGroup;
        private readonly int sectionBits;
        private readonly Span<int> scratch;
        private readonly Span<AacBandQuantization> bands;
        private readonly Span<AacBandQuantization> candidates;

        public AacBandAllocator(ReadOnlySpan<double> spectrum, ReadOnlySpan<double> powered, ReadOnlySpan<double> energy, AacEncodingWindow window,
            Span<int> scratch, Span<AacBandQuantization> bands, Span<AacBandQuantization> candidates, ReadOnlySpan<AacBandZeroThreshold> zeroThresholds)
        {
            this.spectrum = spectrum;
            this.powered = powered;
            this.energy = energy;
            boundaries = window.Boundaries;
            bandsPerGroup = window.BandsPerGroup;
            sectionBits = window.SectionLengthBits;
            this.scratch = scratch;
            this.bands = bands;
            this.candidates = candidates;
            this.zeroThresholds = zeroThresholds;
        }

        public void Allocate(int minimumScale, int budget, CancellationToken token)
        {
            int channelBands = boundaries.Length - 1;
            Span<AacBandQuantization> scaleCache = stackalloc AacBandQuantization[bands.Length * ScaleCacheSlots];
            scaleCache.Fill(new(-1, 0, 0, 0));
            int low = minimumScale;
            int high = AacQuantizer.MaximumScale;
            while (low < high)
            {
                token.ThrowIfCancellationRequested();
                int middle = (low + high) / 2;
                Fill(middle, scaleCache);
                if (Count() <= budget)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }
            Fill(low, scaleCache);
            int channels = bands.Length / channelBands;
            Span<int> channelBits = stackalloc int[channels];
            int currentBits = 0;
            for (int channel = 0; channel < channels; channel++)
            {
                int count = CountChannel(bands.Slice(channel * channelBands, channelBands), channelBands);
                if (count == int.MaxValue)
                {
                    throw new NotSupportedException("The PCM frame cannot fit the configured AAC bit budget.");
                }
                channelBits[channel] = count;
                currentBits += count;
            }
            if (currentBits > budget)
            {
                throw new NotSupportedException("The PCM frame cannot fit the configured AAC bit budget.");
            }
            for (int band = 0; band < bands.Length; band++)
            {
                token.ThrowIfCancellationRequested();
                UpdateCandidates(band, scaleCache);
            }
            Span<int> refinements = stackalloc int[PairCandidates];
            Span<int> savings = stackalloc int[PairCandidates];
            Span<double> refineScores = stackalloc double[PairCandidates];
            Span<double> savingScores = stackalloc double[PairCandidates];
            Span<int> candidateDeltas = stackalloc int[candidates.Length];
            candidateDeltas.Fill(UnmeasuredDelta);
            bool includePlateaus = false;
            for (int move = 0; move < MaximumMoves * channels; move++)
            {
                token.ThrowIfCancellationRequested();
                refinements.Fill(-1);
                savings.Fill(-1);
                refineScores.Fill(double.NegativeInfinity);
                savingScores.Fill(double.NegativeInfinity);
                int first = -1;
                int second = -1;
                double best = 0;
                for (int index = 0; index < candidates.Length; index++)
                {
                    AacBandQuantization candidate = candidates[index];
                    if (!double.IsFinite(candidate.Error))
                    {
                        continue;
                    }
                    int band = index / 2;
                    AacBandQuantization saved = bands[band];
                    int channel = band / channelBands;
                    int extra = candidateDeltas[index];
                    if (extra == UnmeasuredDelta)
                    {
                        extra = AacBandRate.ReplacementDelta(bands.Slice(channel * channelBands, channelBands),
                            band % channelBands, candidate, bandsPerGroup, sectionBits);
                        candidateDeltas[index] = extra;
                    }
                    if (extra == int.MaxValue)
                    {
                        continue;
                    }
                    int count = currentBits + extra;
                    double improvement = saved.Error - candidate.Error;
                    if (improvement > 0)
                    {
                        double score = improvement / Math.Max(1, extra);
                        if (count <= budget && score > best)
                        {
                            best = score;
                            first = index;
                        }
                        if (extra > 0)
                        {
                            Insert(refinements, refineScores, index, score);
                        }
                    }
                    else if (extra < 0)
                    {
                        Insert(savings, savingScores, index, improvement / -extra);
                    }
                }
                if (first < 0)
                {
                    double improvement = 0;
                    foreach (int refinement in refinements)
                    {
                        if (refinement < 0)
                        {
                            continue;
                        }
                        foreach (int saving in savings)
                        {
                            if (saving < 0 || refinement / 2 == saving / 2)
                            {
                                continue;
                            }
                            int firstBand = refinement / 2;
                            int secondBand = saving / 2;
                            AacBandQuantization savedFirst = bands[firstBand];
                            AacBandQuantization savedSecond = bands[secondBand];
                            double reduction = savedFirst.Error + savedSecond.Error - candidates[refinement].Error - candidates[saving].Error;
                            if (reduction <= improvement)
                            {
                                continue;
                            }
                            int count = Estimate(channelBits, currentBits, firstBand, secondBand,
                                candidates[refinement], candidates[saving],
                                candidateDeltas[refinement], candidateDeltas[saving]);
                            if (count <= budget)
                            {
                                improvement = reduction;
                                first = refinement;
                                second = saving;
                            }
                        }
                    }
                }
                if (first < 0)
                {
                    if (!includePlateaus)
                    {
                        includePlateaus = true;
                        for (int band = 0; band < bands.Length; band++)
                        {
                            if (bands[band].Book == 0)
                            {
                                UpdateCandidates(band, scaleCache, includePlateaus);
                                candidateDeltas[band * 2] = UnmeasuredDelta;
                                candidateDeltas[band * 2 + 1] = UnmeasuredDelta;
                            }
                        }
                        continue;
                    }
                    return;
                }
                int firstBandIndex = first / 2;
                int change = candidateDeltas[first];
                ApplyRateChange(firstBandIndex, candidates[first], candidateDeltas);
                UpdateCandidates(firstBandIndex, scaleCache, includePlateaus);
                if (second < 0)
                {
                    channelBits[firstBandIndex / channelBands] += change;
                    currentBits += change;
                    continue;
                }
                int secondBandIndex = second / 2;
                int secondChange = candidateDeltas[second];
                ApplyRateChange(secondBandIndex, candidates[second], candidateDeltas);
                UpdateCandidates(secondBandIndex, scaleCache, includePlateaus);
                int firstChannel = firstBandIndex / channelBands;
                int secondChannel = secondBandIndex / channelBands;
                if (secondChannel == firstChannel)
                {
                    UpdateChannelBits(firstBandIndex, channelBits, ref currentBits);
                }
                else
                {
                    channelBits[firstChannel] += change;
                    channelBits[secondChannel] += secondChange;
                    currentBits += change + secondChange;
                }
            }
        }

        private void UpdateChannelBits(int band, scoped Span<int> channelBits, ref int total)
        {
            int channelBands = boundaries.Length - 1;
            int channel = band / channelBands;
            int count = CountChannel(bands.Slice(channel * channelBands, channelBands), channelBands);
            total += count - channelBits[channel];
            channelBits[channel] = count;
        }

        private void ApplyRateChange(int band, AacBandQuantization replacement, scoped Span<int> candidateDeltas)
        {
            AacBandQuantization previous = bands[band];
            bands[band] = replacement;
            int channelBands = boundaries.Length - 1;
            int channelStart = band - band % channelBands;
            (int start, int length) = AacBandRate.ChangedRange(bands.Slice(channelStart, channelBands),
                band - channelStart, previous, bandsPerGroup);
            candidateDeltas.Slice((channelStart + start) * 2, length * 2).Fill(UnmeasuredDelta);
        }

        private void Fill(int scale, scoped Span<AacBandQuantization> scaleCache)
        {
            for (int band = 0; band < bands.Length; band++)
            {
                bands[band] = Measure(band, scale, scaleCache);
            }
        }

        private AacBandQuantization Measure(int band, int scale, scoped Span<AacBandQuantization> scaleCache)
        {
            AacBandZeroThreshold threshold = zeroThresholds[band];
            if (scale > threshold.LastNonzeroScale)
            {
                return new(scale, 0, 0, threshold.ZeroError);
            }
            int slot = band * ScaleCacheSlots + (scale & (ScaleCacheSlots - 1));
            ref AacBandQuantization cached = ref scaleCache[slot];
            if (cached.Scale == scale)
            {
                return cached;
            }

            int channelBands = boundaries.Length - 1;
            int localBand = band % channelBands;
            int start = band / channelBands * boundaries[^1] + boundaries[localBand];
            int count = boundaries[localBand + 1] - boundaries[localBand];
            AacBandQuantization measured = AacBandQuantization.Measure(spectrum.Slice(start, count), powered.Slice(start, count), scratch[..count], scale);
            double channelEnergy = energy[band / channelBands];
            if (energy.Length > 1 && channelEnergy != 0 && double.IsFinite(measured.Error))
            {
                measured = measured with { Error = measured.Error / channelEnergy };
            }
            cached = measured;
            return measured;
        }

        private int Count()
        {
            int channelBands = boundaries.Length - 1;
            int total = 0;
            for (int offset = 0; offset < bands.Length; offset += channelBands)
            {
                int count = CountChannel(bands.Slice(offset, channelBands), channelBands);
                if (count == int.MaxValue)
                {
                    return int.MaxValue;
                }
                total += count;
            }
            return total;
        }

        private int CountChannel(ReadOnlySpan<AacBandQuantization> channel, int channelBandCount) =>
            channelBandCount <= bandsPerGroup
                ? AacChannelEncoder.CountSingleGroup(channel, sectionBits)
                : AacChannelEncoder.Count(channel, bandsPerGroup, sectionBits);

        private int Estimate(scoped ReadOnlySpan<int> channelBits, int total, int firstBand, int secondBand,
            AacBandQuantization firstReplacement, AacBandQuantization secondReplacement,
            int firstDelta, int secondDelta)
        {
            int channelBands = boundaries.Length - 1;
            int firstChannel = firstBand / channelBands;
            int secondChannel = secondBand / channelBands;
            if (firstChannel != secondChannel)
            {
                return total + firstDelta + secondDelta;
            }

            AacBandQuantization savedFirst = bands[firstBand];
            AacBandQuantization savedSecond = bands[secondBand];
            bands[firstBand] = firstReplacement;
            bands[secondBand] = secondReplacement;
            int first = CountChannel(bands.Slice(firstChannel * channelBands, channelBands), channelBands);
            bands[firstBand] = savedFirst;
            bands[secondBand] = savedSecond;
            if (first == int.MaxValue)
            {
                return int.MaxValue;
            }
            int result = total - channelBits[firstChannel] + first;
            return result;
        }

        private void UpdateCandidates(int band, scoped Span<AacBandQuantization> scaleCache, bool includePlateaus = false)
        {
            AacBandQuantization current = bands[band];
            int refinement = current.Scale - 1;
            int directions = 2;
            if (current.Book == 0 && includePlateaus)
            {
                refinement = zeroThresholds[band].CoarsestNonzeroScale(refinement);
                directions = 1;
                candidates[band * 2 + 1] = new(current.Scale, 0, 0, double.PositiveInfinity);
            }
            for (int direction = 0; direction < directions; direction++)
            {
                AacBandQuantization best = new(current.Scale, 0, 0, double.PositiveInfinity);
                double score = double.NegativeInfinity;
                for (int step = 1; step <= CandidateSteps; step++)
                {
                    int scale = direction == 0 ? refinement - step + 1 : current.Scale + step;
                    if (scale is < 0 or > AacQuantizer.MaximumScale)
                    {
                        break;
                    }
                    AacBandQuantization candidate = Measure(band, scale, scaleCache);
                    if (!double.IsFinite(candidate.Error))
                    {
                        continue;
                    }
                    double improvement = current.Error - candidate.Error;
                    int extra = candidate.Bits - current.Bits;
                    double merit;
                    if (improvement > 0)
                    {
                        merit = improvement / Math.Max(1, extra);
                    }
                    else if (extra < 0)
                    {
                        merit = improvement / -extra;
                    }
                    else
                    {
                        continue;
                    }
                    if (merit > score)
                    {
                        best = candidate;
                        score = merit;
                    }
                }
                candidates[band * 2 + direction] = best;
            }
        }

        private static void Insert(Span<int> indices, Span<double> scores, int index, double score)
        {
            for (int position = 0; position < indices.Length; position++)
            {
                if (score > scores[position])
                {
                    for (int next = indices.Length - 1; next > position; next--)
                    {
                        indices[next] = indices[next - 1];
                        scores[next] = scores[next - 1];
                    }
                    indices[position] = index;
                    scores[position] = score;
                    return;
                }
            }
        }
    }
}
