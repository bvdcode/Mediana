// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    /// <summary>Built-in registrations from the Mediana.Auto catalog.</summary>
    public static class MediaEngineBuilderExtensions
    {
        /// <summary>Registers all built-in audio and video decoders, leaving container selection
        /// and per-session buffer budgets to the caller. Returns the same builder.</summary>
        /// <param name="builder">The engine builder to extend.</param>
        /// <param name="warningHandler">Receives decoder warnings during media processing.</param>
        /// <exception cref="ArgumentException">An implementation is already registered.
        /// The builder remains unchanged on conflict.</exception>
        public static MediaEngineBuilder AddAudioVideoDecoders(this MediaEngineBuilder builder,
            Action<string>? warningHandler = null)
        {
            ArgumentNullException.ThrowIfNull(builder);
            MediaCatalog catalog = new(warningHandler);
            return builder.AddDecodersFrom(catalog.CreateDecoderBuilder());
        }
    }
}
