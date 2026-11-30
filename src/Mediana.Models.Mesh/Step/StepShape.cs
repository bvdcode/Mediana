// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Models.Mesh
{
    internal readonly record struct StepShape(int[] Items, int Context)
    {
        internal static StepShape Find(StepDocument part, CancellationToken token)
        {
            StepShape? tessellated = null;
            foreach (StepEntity entity in part.Entities.Values)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> name = part.Name(entity);
                if (name.SequenceEqual("NEXT_ASSEMBLY_USAGE_OCCURRENCE"u8)
                    || name.SequenceEqual("CONTEXT_DEPENDENT_SHAPE_REPRESENTATION"u8))
                {
                    throw new NotSupportedException("STEP assembly placement is unsupported.");
                }

                if (part.Schema == StepSchema.Ap242 && name.SequenceEqual("TESSELLATED_SHAPE_REPRESENTATION"u8))
                {
                    StepShape candidate = Read(part, entity);
                    if (tessellated is StepShape previous && !SameRepresentation(previous, candidate))
                    {
                        throw new NotSupportedException("STEP preview requires a single tessellated part representation.");
                    }
                    tessellated = candidate;
                }
            }

            return tessellated ?? throw new NotSupportedException("No supported STEP tessellated part representation was found.");
        }

        private static StepShape Read(StepDocument part, StepEntity entity)
        {
            StepSyntax args = part.Parameters(entity);
            args.Require((byte)'(');
            args.String();
            args.Require((byte)',');
            List<int> items = args.References();
            args.Require((byte)',');
            int context = args.Reference();
            args.Require((byte)')');
            items.RemoveAll(id => part.Is(part.Get(id), "AXIS2_PLACEMENT_3D"u8));
            if (items.Count == 0) { throw new InvalidDataException("STEP shape representation contains no geometry."); }
            items.Sort();
            return new(items.ToArray(), context);
        }

        private static bool SameRepresentation(StepShape first, StepShape second) =>
            first.Context == second.Context && first.Items.AsSpan().SequenceEqual(second.Items);
    }
}
