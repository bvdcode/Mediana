// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Collections.Generic;
using System.IO;

namespace Mediana.Images.Heif.Container
{
    /// <summary>
    /// Owns immutable item metadata; encoded extents remain views of document storage.
    /// </summary>
    /// <remarks>
    /// A single extent is borrowed without allocation. Multiple extents are concatenated into
    /// decode-call storage, bounded before allocating; neither path mutates document bytes.
    /// </remarks>
    internal class HeifItem(uint id, uint type, bool hidden, int constructionMethod, ulong baseOffset,
        IReadOnlyList<ItemExtent> extents, IReadOnlyList<PropertyAssociation> associations,
        IReadOnlyDictionary<uint, IReadOnlyList<uint>> references)
    {
        public uint Id { get; } = id;
        public uint Type { get; } = type;
        public bool Hidden { get; } = hidden;
        public int ConstructionMethod { get; } = constructionMethod;
        public ulong BaseOffset { get; } = baseOffset;
        public IReadOnlyList<ItemExtent> Extents { get; } = extents;
        public IReadOnlyList<PropertyAssociation> Associations { get; } = associations;
        public IReadOnlyDictionary<uint, IReadOnlyList<uint>> References { get; } = references;

        public ReadOnlyMemory<byte> ReadData(ReadOnlyMemory<byte> file, ReadOnlyMemory<byte> itemData, int maxBytes)
        {
            ReadOnlyMemory<byte> source;
            switch (ConstructionMethod)
            {
                case 0:
                    source = file;
                    break;
                case 1:
                    source = itemData;
                    break;
                default:
                    throw new UnsupportedHeicFeatureException("item construction method " + ConstructionMethod);
            }

            if (Extents.Count == 0)
            {
                throw new InvalidDataException("Item has no data extents.");
            }
            int total = 0;
            for (int index = 0; index < Extents.Count; index++)
            {
                (int offset, int length) = ResolveExtent(source.Length, index);
                if (length > maxBytes - total)
                {
                    throw new InvalidDataException("Item byte limit exceeded.");
                }
                if (Extents.Count == 1) { return source.Slice(offset, length); }
                total += length;
            }

            byte[] result = new byte[total];
            int target = 0;
            for (int index = 0; index < Extents.Count; index++)
            {
                (int offset, int length) = ResolveExtent(source.Length, index);
                source.Slice(offset, length).CopyTo(result.AsMemory(target));
                target += length;
            }

            return result;
        }

        private (int Offset, int Length) ResolveExtent(int sourceLength, int index)
        {
            ItemExtent extent = Extents[index];
            if (BaseOffset > (ulong)sourceLength || extent.Offset > (ulong)sourceLength - BaseOffset)
            {
                throw new InvalidDataException("Item extent exceeds its data source.");
            }
            int offset = (int)(BaseOffset + extent.Offset);
            int remaining = sourceLength - offset;
            if (extent.Length == 0)
            {
                if (index != Extents.Count - 1) { throw new InvalidDataException("Only a final item extent may extend to the end of its data source."); }
                return (offset, remaining);
            }
            if (extent.Length > (ulong)remaining)
            {
                throw new InvalidDataException("Item extent exceeds its data source.");
            }
            return (offset, (int)extent.Length);
        }
    }
}
