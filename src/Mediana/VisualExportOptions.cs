// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana
{
    /// <summary>Presentation policy for preview and animation export. Compatible mode supplies display defaults for missing metadata.</summary>
    public record VisualExportOptions
    {
        public MediaValidationMode ValidationMode { get; init; }

        public VisualOpenOptions Input { get; init; } = new();
        public int MaximumWidth { get; init; } = int.MaxValue;
        public int MaximumHeight { get; init; } = int.MaxValue;
        /// <summary>Explicit single-field spatial interpolation for interlaced input. Null preserves the decoded scan structure.</summary>
        public VideoFieldSelection? InterlacedField { get => ValidationMode.AllowsRecovery() ? field : null; init; } = VideoFieldSelection.Leading;
        public Func<VideoFormat, VideoColorInfo>? ColorResolver { get => ValidationMode.AllowsRecovery() ? field : null; init; } = PreviewColorPolicy.Resolve;
        /// <summary>Explicit PQ/HLG conversion to sRGB. Null keeps HDR conversion strict.</summary>
        public HdrToneMappingOptions? ToneMapping { get => ValidationMode.AllowsRecovery() ? field : null; init; } = new();
        /// <summary>Explicit display interpretation when the source omits sample aspect ratio. Null requires a declared value.</summary>
        public SampleAspectRatio? UnspecifiedSampleAspectRatio { get => ValidationMode.AllowsRecovery() ? field : null; init; } = SampleAspectRatio.Square;
        public Action<string>? WarningHandler { get; init; }

        internal void Validate()
        {
            ArgumentNullException.ThrowIfNull(Input);
            Input.Validate();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumHeight);
            if (InterlacedField is VideoFieldSelection selection && !Enum.IsDefined(selection))
            {
                throw new ArgumentOutOfRangeException(nameof(InterlacedField));
            }
            UnspecifiedSampleAspectRatio?.Validate();
        }
    }
}
