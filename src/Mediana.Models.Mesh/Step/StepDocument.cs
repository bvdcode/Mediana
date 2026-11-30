// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Models.Mesh
{
    internal class StepDocument(ReadOnlyMemory<byte> input, Dictionary<int, StepEntity> entities, StepSchema schema, CancellationToken token)
    {
        internal StepSchema Schema => schema;
        internal IReadOnlyDictionary<int, StepEntity> Entities => entities;

        internal static StepDocument Read(ReadOnlyMemory<byte> input, int maximumEntities, CancellationToken token)
        {
            StepSyntax reader = new(input.Span, token);
            reader.Require("ISO-10303-21"u8);
            reader.Require((byte)';');
            reader.Require("HEADER"u8);
            reader.Require((byte)';');
            ReadHeaderRecord(ref reader, "FILE_DESCRIPTION"u8);
            ReadHeaderRecord(ref reader, "FILE_NAME"u8);
            if (!reader.Word().SequenceEqual("FILE_SCHEMA"u8)) { throw reader.Error("Expected FILE_SCHEMA."); }
            reader.Require((byte)'(');
            reader.Require((byte)'(');
            StepSchema schema = ReadSchema(reader.String());
            if (reader.Take((byte)',')) { throw new NotSupportedException("STEP exchange structures with multiple schemas are unsupported."); }
            reader.Require((byte)')');
            reader.Require((byte)')');
            reader.Require((byte)';');
            while (!reader.Word().SequenceEqual("ENDSEC"u8))
            {
                reader.SkipList();
                reader.Require((byte)';');
            }
            reader.Require((byte)';');
            if (!reader.Word().SequenceEqual("DATA"u8)) { throw new NotSupportedException("STEP requires one inline DATA section for a preview."); }
            if (reader.Peek() == '(') { throw new NotSupportedException("Named STEP DATA sections are unsupported."); }
            reader.Require((byte)';');

            Dictionary<int, StepEntity> entities = [];
            while (reader.Peek() == '#')
            {
                token.ThrowIfCancellationRequested();
                if (entities.Count == maximumEntities) { throw reader.Error("Entity count exceeds MaxEntityCount."); }
                int id = reader.Reference();
                reader.Require((byte)'=');
                int start = reader.Position;
                Range name = default;
                if (reader.Take((byte)'('))
                {
                    do
                    {
                        reader.Word();
                        reader.SkipList();
                    }
                    while (!reader.Take((byte)')'));
                }
                else
                {
                    ReadOnlySpan<byte> type = reader.Word();
                    name = (reader.Position - type.Length)..reader.Position;
                    start = reader.Position;
                    reader.SkipList();
                }
                if (!entities.TryAdd(id, new(name, start..reader.Position))) { throw reader.Error("Duplicate entity instance identifier."); }
                reader.Require((byte)';');
            }
            reader.Require("ENDSEC"u8);
            reader.Require((byte)';');
            if (reader.Peek() == 'D') { throw new NotSupportedException("Multiple STEP DATA sections are unsupported."); }
            reader.Require("END-ISO-10303-21"u8);
            reader.Require((byte)';');
            if (!reader.End) { throw reader.Error("Unexpected data after the exchange structure."); }
            return new(input, entities, schema, token);
        }

        internal ReadOnlySpan<byte> Name(StepEntity entity) => input.Span[entity.Name];
        internal bool Is(StepEntity entity, ReadOnlySpan<byte> name) => Name(entity).SequenceEqual(name);
        internal StepSyntax Parameters(StepEntity entity) => new(input.Span[entity.Parameters], token, entity.Parameters.Start.Value);

        internal StepEntity Get(int id) => entities.TryGetValue(id, out StepEntity entity)
            ? entity
            : throw new InvalidDataException($"STEP references missing entity #{id}.");

        internal StepSyntax Arguments(int id, ReadOnlySpan<byte> type)
        {
            StepEntity entity = Get(id);
            if (!Is(entity, type)) { throw new InvalidDataException($"STEP entity #{id} has an unexpected type."); }
            StepSyntax reader = Parameters(entity);
            reader.Require((byte)'(');
            return reader;
        }

        private static void ReadHeaderRecord(ref StepSyntax reader, ReadOnlySpan<byte> name)
        {
            if (!reader.Word().SequenceEqual(name)) { throw reader.Error("Unexpected mandatory header record."); }
            reader.SkipList();
            reader.Require((byte)';');
        }

        private static StepSchema ReadSchema(ReadOnlySpan<byte> schema)
        {
            int separator = schema.IndexOfAny((byte)' ', (byte)'{');
            if (separator >= 0) { schema = schema[..separator]; }
            if (schema.SequenceEqual("AP242_MANAGED_MODEL_BASED_3D_ENGINEERING_MIM_LF"u8)) { return StepSchema.Ap242; }
            if (schema.SequenceEqual("CONFIG_CONTROL_DESIGN"u8)
                || schema.SequenceEqual("AP203_CONFIGURATION_CONTROLLED_3D_DESIGN_OF_MECHANICAL_PARTS_AND_ASSEMBLIES_MIM_LF"u8)) { return StepSchema.Ap203; }
            if (schema.SequenceEqual("AUTOMOTIVE_DESIGN"u8)
                || schema.SequenceEqual("AUTOMOTIVE_DESIGN_CC2"u8)) { return StepSchema.Ap214; }
            throw new NotSupportedException("The STEP schema is outside AP203, AP214 and AP242.");
        }
    }
}
