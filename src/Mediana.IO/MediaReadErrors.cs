// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml;

namespace Mediana.IO
{
    /// <summary>Classifies failures from media reads without inspecting messages or wrapping stream exceptions.</summary>
    public static class MediaReadErrors
    {
        private static readonly ConditionalWeakTable<Exception, object> SourceFailures = new();

        /// <summary>Exceptions thrown by the input stream take precedence over their type.
        /// Cancellation, resource limits and unrelated errors return <see cref="MediaReadErrorKind.Other"/>.</summary>
        public static MediaReadErrorKind Classify(Exception error)
        {
            ArgumentNullException.ThrowIfNull(error);
            if (SourceFailures.TryGetValue(error, out _))
            {
                return MediaReadErrorKind.Source;
            }
            return error switch
            {
                InvalidDataException or XmlException or JsonException => MediaReadErrorKind.InvalidData,
                NotSupportedException => MediaReadErrorKind.Unsupported,
                _ => MediaReadErrorKind.Other
            };
        }

        internal static void RecordSourceFailure(Exception error)
        {
            SourceFailures.GetValue(error, static _ => new object());
            System.Diagnostics.Trace.TraceError("Media input stream failed with {0}.", error.GetType().Name);
        }
    }
}
