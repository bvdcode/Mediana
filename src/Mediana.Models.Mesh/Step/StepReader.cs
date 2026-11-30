// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Models.Mesh
{
    /// <summary>Loads preview geometry from a supported single-part STEP Part 21 exchange structure.</summary>
    public static class StepReader
    {
        /// <summary>Recognizes the STEP Part 21 physical file marker.</summary>
        public static bool HasSignature(ReadOnlySpan<byte> data) => data.StartsWith("ISO-10303-21;"u8);

        /// <summary>Consumes bounded input from the current position while leaving the stream open.</summary>
        public static async Task<TriangleMesh> ReadAsync(Stream source, StepReaderOptions? options = null, CancellationToken cancellationToken = default)
        {
            options ??= new();
            options.Validate();
            using MemoryStream input = await BoundedInput.ReadAsync(source, options.MaxInputBytes, cancellationToken).ConfigureAwait(false);
            return Read(input.GetBuffer().AsMemory(0, checked((int)input.Length)), options, cancellationToken);
        }

        /// <summary>Reads borrowed file bytes and returns an independent triangle mesh in millimetres.</summary>
        public static TriangleMesh Read(ReadOnlyMemory<byte> input, StepReaderOptions? options = null, CancellationToken cancellationToken = default)
        {
            options ??= new();
            options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            if (input.Length > options.MaxInputBytes) { throw new InvalidDataException("STEP exceeds MaxInputBytes."); }

            StepDocument part = StepDocument.Read(input, options.MaxEntityCount, cancellationToken);
            StepShape shape = StepShape.Find(part, cancellationToken);
            StepMeshBuilder mesh = new(options, StepUnits.Millimetres(part, shape.Context));
            switch (shape.Kind)
            {
                case StepShapeKind.Tessellated:
                    new StepTessellation(part, mesh, options, cancellationToken).Read(shape.Items);
                    break;
                case StepShapeKind.AdvancedBoundary:
                    new StepBoundary(part, mesh, cancellationToken).Read(shape.Items);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(input));
            }
            return mesh.Build();
        }
    }
}
