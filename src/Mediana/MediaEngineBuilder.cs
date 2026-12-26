// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core.Audio;
using Mediana.Core.Video;
using Mediana.Core;

namespace Mediana
{
    /// <summary>Explicit registration without runtime discovery. Build produces an independent registry snapshot.</summary>
    public class MediaEngineBuilder
    {
        private readonly List<IContainerReaderFactory> containers = [];
        private readonly List<IVideoDecoderFactory> decoders = [];
        private readonly List<IAudioDecoderFactory> audioDecoders = [];
        private readonly List<IStreamMetadataReader> metadataReaders = [];
        private readonly List<IImageDecoder> imageDecoders = [];
        private readonly List<IImageInspector> imageInspectors = [];
        private readonly List<IAudioEncoderFactory> audioEncoders = [];
        private readonly List<IVideoEncoderFactory> videoEncoders = [];
        private readonly List<IContainerWriterFactory> writers = [];
        private MediaResourceSet resources = MediaResourceSet.Empty;

        /// <summary>Shares explicit resource providers with image and document decoding, including nested resources.</summary>
        public MediaEngineBuilder UseResources(MediaResourceSet resources)
        {
            ArgumentNullException.ThrowIfNull(resources);
            this.resources = resources;
            return this;
        }

        public MediaEngineBuilder AddAudioEncoder(IAudioEncoderFactory factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            RegisterOutput(audioEncoders, factory, factory.ImplementationId, factory.CodecId,
                static item => (item.ImplementationId, item.CodecId));
            return this;
        }

        public MediaEngineBuilder AddVideoEncoder(IVideoEncoderFactory factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            RegisterOutput(videoEncoders, factory, factory.ImplementationId, factory.CodecId,
                static item => (item.ImplementationId, item.CodecId));
            return this;
        }

        public MediaEngineBuilder AddContainerWriter(IContainerWriterFactory factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            RegisterOutput(writers, factory, factory.ImplementationId, factory.FormatId,
                static item => (item.ImplementationId, item.FormatId));
            return this;
        }

        private static void ValidateOutputRegistration(string implementation, string format, IEnumerable<(string Implementation, string Format)> existing)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(implementation);
            ArgumentException.ThrowIfNullOrWhiteSpace(format);
            EnsureUnique(existing, item => item.Implementation == implementation || item.Format == format,
                "An output implementation for this identifier is already registered.");
        }

        private static void RegisterOutput<TFactory>(List<TFactory> destination, TFactory factory,
            string implementation, string format, Func<TFactory, (string Implementation, string Format)> descriptor)
        {
            ValidateOutputRegistration(implementation, format, destination.Select(descriptor));
            destination.Add(factory);
        }

        public MediaEngineBuilder AddContainer(IContainerReaderFactory factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            ArgumentException.ThrowIfNullOrWhiteSpace(factory.ImplementationId);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(factory.ProbeLength);
            EnsureUnique(containers, item => item.ImplementationId == factory.ImplementationId,
                $"Container implementation '{factory.ImplementationId}' is already registered.", nameof(factory));
            containers.Add(factory);
            return this;
        }

        public MediaEngineBuilder AddVideoDecoder(IVideoDecoderFactory factory)
        {
            RegisterDecoder<VideoFrame, IVideoDecoderFactory>(decoders, factory);
            return this;
        }

        public MediaEngineBuilder AddAudioDecoder(IAudioDecoderFactory factory)
        {
            RegisterDecoder<AudioFrame, IAudioDecoderFactory>(audioDecoders, factory);
            return this;
        }

        internal MediaEngineBuilder AddDecodersFrom(MediaEngineBuilder source)
        {
            foreach (IAudioDecoderFactory factory in source.audioDecoders)
            {
                ValidateDecoder<AudioFrame, IAudioDecoderFactory>(factory, audioDecoders);
            }
            foreach (IVideoDecoderFactory factory in source.decoders)
            {
                ValidateDecoder<VideoFrame, IVideoDecoderFactory>(factory, decoders);
            }
            audioDecoders.AddRange(source.audioDecoders);
            decoders.AddRange(source.decoders);
            return this;
        }

        public MediaEngineBuilder AddStreamMetadataReader(IStreamMetadataReader reader)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentException.ThrowIfNullOrWhiteSpace(reader.ImplementationId);
            ArgumentException.ThrowIfNullOrWhiteSpace(reader.CodecId);
            EnsureUnique(metadataReaders, item => item.ImplementationId == reader.ImplementationId || item.CodecId == reader.CodecId,
                "A metadata reader with the same implementation or codec identifier is already registered.", nameof(reader));
            metadataReaders.Add(reader);
            return this;
        }

        /// <summary>Registers image metadata without requiring a pixel decoder. Explicit inspectors take precedence in metadata operations.</summary>
        public MediaEngineBuilder AddImageInspector(IImageInspector reader)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentException.ThrowIfNullOrWhiteSpace(reader.ImplementationId);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reader.ProbeLength);
            EnsureUnique(imageInspectors, item => item.ImplementationId == reader.ImplementationId,
                "An image metadata reader with the same identifier is already registered.", nameof(reader));
            imageInspectors.Add(reader);
            return this;
        }

        public MediaEngineBuilder AddImageDecoder(IImageDecoder decoder)
        {
            ValidateImageDecoder(decoder);
            EnsureUnique(imageDecoders, item => item.ImplementationId == decoder.ImplementationId,
                $"Image decoder '{decoder.ImplementationId}' is already registered.", nameof(decoder));
            imageDecoders.Add(decoder);
            return this;
        }

        /// <summary>Reconfigures an existing image implementation while preserving all other resource decoders.</summary>
        public MediaEngineBuilder ReplaceImageDecoder(IImageDecoder decoder)
        {
            ValidateImageDecoder(decoder);
            int index = imageDecoders.FindIndex(item => item.ImplementationId == decoder.ImplementationId);
            if (index < 0) { throw new ArgumentException("No image decoder with this implementation identifier is registered.", nameof(decoder)); }
            imageDecoders[index] = decoder;
            return this;
        }

        private static void ValidateImageDecoder(IImageDecoder decoder)
        {
            ArgumentNullException.ThrowIfNull(decoder);
            ArgumentException.ThrowIfNullOrWhiteSpace(decoder.ImplementationId);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(decoder.ProbeLength);
            new ImageDecodeRequest().Validate(decoder.Features);
        }

        private static void ValidateDecoder<TFrame, TFactory>(TFactory factory, IEnumerable<TFactory> existing)
            where TFrame : class, IDisposable
            where TFactory : IDecoderFactory<TFrame>
        {
            ArgumentNullException.ThrowIfNull(factory);
            ArgumentException.ThrowIfNullOrWhiteSpace(factory.ImplementationId);
            ArgumentException.ThrowIfNullOrWhiteSpace(factory.CodecId);
            EnsureUnique(existing, item => item.ImplementationId == factory.ImplementationId,
                $"Decoder implementation '{factory.ImplementationId}' is already registered.", nameof(factory));
        }

        private static void RegisterDecoder<TFrame, TFactory>(List<TFactory> destination, TFactory factory)
            where TFrame : class, IDisposable
            where TFactory : IDecoderFactory<TFrame>
        {
            ValidateDecoder<TFrame, TFactory>(factory, destination);
            destination.Add(factory);
        }

        private static void EnsureUnique<T>(IEnumerable<T> existing, Func<T, bool> conflict, string message, string? paramName = null)
        {
            if (existing.Any(conflict))
            {
                throw new ArgumentException(message, paramName);
            }
        }

        public MediaEngine Build() => new(containers.ToArray(), decoders.ToArray(), audioDecoders.ToArray(), metadataReaders.ToArray(), imageDecoders.ToArray(), audioEncoders.ToArray(), videoEncoders.ToArray(), writers.ToArray(), resources, imageInspectors.ToArray());
    }
}
