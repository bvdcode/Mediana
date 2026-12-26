// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Core.Memory;
using System.Runtime.InteropServices;

namespace Mediana.Processing.Audio
{
    /// <summary>Applies an explicit output-by-input channel matrix. No implicit speaker mapping,
    /// gain normalization or clipping is applied. Output is interleaved floating-point PCM with preserved timing.</summary>
    public class AudioChannelMixer
    {
        private readonly double[] coefficients;

        public AudioChannelMixer(AudioFormat inputFormat, string[] outputChannels, ReadOnlySpan<double> coefficients)
            : this(inputFormat, outputChannels, coefficients, AudioSampleFormat.Float64)
        {
        }

        public AudioChannelMixer(AudioFormat inputFormat, string[] outputChannels, ReadOnlySpan<double> coefficients,
            AudioSampleFormat outputSampleFormat)
        {
            ArgumentNullException.ThrowIfNull(inputFormat);
            ArgumentNullException.ThrowIfNull(outputChannels);
            if (outputSampleFormat is not (AudioSampleFormat.Float32 or AudioSampleFormat.Float64))
            {
                throw new ArgumentOutOfRangeException(nameof(outputSampleFormat), "Channel mixing requires floating-point output.");
            }
            OutputFormat = new AudioFormat(inputFormat.SampleRate, outputSampleFormat,
                AudioStorageLayout.Interleaved, outputChannels);
            if (coefficients.Length != checked(inputFormat.Channels.Count * outputChannels.Length))
            {
                throw new ArgumentException("The matrix must contain one coefficient per output/input channel pair.", nameof(coefficients));
            }
            foreach (double coefficient in coefficients)
            {
                if (!double.IsFinite(coefficient))
                {
                    throw new ArgumentException("Channel coefficients must be finite.", nameof(coefficients));
                }
            }
            InputFormat = inputFormat;
            this.coefficients = coefficients.ToArray();
        }

        public AudioFormat InputFormat { get; }
        public AudioFormat OutputFormat { get; }

        public AudioFrame Apply(AudioFrame input, MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(allocator);
            PcmSampleAccess.RequireFormat(input.Format, InputFormat);
            cancellationToken.ThrowIfCancellationRequested();
            using WritableMediaBuffer writable = allocator.Allocate(OutputFormat.GetBufferSize(input.SamplesPerChannel));
            if (InputFormat.Layout == AudioStorageLayout.Interleaved && InputFormat.SampleFormat == AudioSampleFormat.Float32 &&
                OutputFormat.Layout == AudioStorageLayout.Interleaved && OutputFormat.SampleFormat == AudioSampleFormat.Float64)
            {
                MixInterleavedFloat32(input, writable.Memory.Span, cancellationToken);
            }
            else
            {
                MixGeneral(input, writable.Memory.Span, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            using MediaBuffer buffer = writable.Publish();
            return new AudioFrame(OutputFormat, input.SamplesPerChannel, buffer, input.Timestamp);
        }

        private void MixInterleavedFloat32(AudioFrame input, Span<byte> output, CancellationToken cancellationToken)
        {
            ReadOnlySpan<float> source = MemoryMarshal.Cast<byte, float>(input.GetPlane(0).Span);
            Span<double> destination = MemoryMarshal.Cast<byte, double>(output);
            int inputChannels = InputFormat.Channels.Count;
            int outputChannels = OutputFormat.Channels.Count;
            for (int sample = 0; sample < input.SamplesPerChannel; sample++)
            {
                if ((sample & 255) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                int sourceOffset = sample * inputChannels;
                int destinationOffset = sample * outputChannels;
                for (int outputChannel = 0; outputChannel < outputChannels; outputChannel++)
                {
                    double value = 0;
                    int coefficientOffset = outputChannel * inputChannels;
                    for (int inputChannel = 0; inputChannel < inputChannels; inputChannel++)
                    {
                        float sampleValue = source[sourceOffset + inputChannel];
                        if (!float.IsFinite(sampleValue))
                        {
                            throw new InvalidDataException("Audio processing requires finite PCM samples.");
                        }
                        value += (double)sampleValue * coefficients[coefficientOffset + inputChannel];
                    }
                    if (!double.IsFinite(value))
                    {
                        throw new InvalidDataException("Audio processing produced a non-finite sample.");
                    }
                    destination[destinationOffset + outputChannel] = value;
                }
            }
        }

        private void MixGeneral(AudioFrame input, Span<byte> destination, CancellationToken cancellationToken)
        {
            for (int sample = 0; sample < input.SamplesPerChannel; sample++)
            {
                if ((sample & 255) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                for (int output = 0; output < OutputFormat.Channels.Count; output++)
                {
                    double value = 0;
                    for (int channel = 0; channel < InputFormat.Channels.Count; channel++)
                    {
                        value += PcmSampleAccess.Read(input, sample, channel)
                            * coefficients[output * InputFormat.Channels.Count + channel];
                    }
                    int offset = (sample * OutputFormat.Channels.Count + output) * OutputFormat.BytesPerSample;
                    PcmSampleAccess.Write(destination[offset..], OutputFormat.SampleFormat, value);
                }
            }
        }
    }
}
