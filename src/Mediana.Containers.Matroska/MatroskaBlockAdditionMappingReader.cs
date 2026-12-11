// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Matroska
{
    internal static class MatroskaBlockAdditionMappingReader
    {
        public const uint ElementId = 0x41E4;
        private const uint Id = 0x41F0;
        private const uint Type = 0x41E7;
        private const uint Name = 0x41A4;
        private const uint ExtraData = 0x41ED;
        private static ReadOnlySpan<uint> Fields => [Id, Type, Name, ExtraData];

        public static async ValueTask<MatroskaBlockAdditionMapping> ReadAsync(MatroskaMetadataReader reader,
            EbmlElement mapping, CancellationToken token)
        {
            reader.ValidateMaster(mapping, ElementId);
            ulong? id = null;
            ulong type = 0;
            string? name = null;
            ReadOnlyMemory<byte>? extraData = null;
            MatroskaFieldSet seen = new();
            long offset = mapping.DataOffset;
            while (await reader.ReadChildAsync(mapping, offset, token).ConfigureAwait(false) is EbmlElement child)
            {
                offset = child.EndOffset!.Value;
                if (!seen.TryMark(child.Id, Fields))
                {
                    continue;
                }
                switch (child.Id)
                {
                    case Id:
                        id = await reader.ReadUnsignedAsync(child, 0, token).ConfigureAwait(false);
                        break;
                    case Type:
                        type = await reader.ReadUnsignedAsync(child, 0, token).ConfigureAwait(false);
                        break;
                    case Name:
                        name = await reader.ReadTextAsync(child, false, token).ConfigureAwait(false);
                        break;
                    case ExtraData:
                        extraData = await reader.ReadBinaryAsync(child, token).ConfigureAwait(false);
                        break;
                }
            }
            if (id is ulong value && (type == 0 ? value != 1 : value < 2))
            {
                throw new InvalidDataException("The Matroska BlockAddIDValue disagrees with its registered type.");
            }
            return new(id, type, name, extraData);
        }
    }
}
