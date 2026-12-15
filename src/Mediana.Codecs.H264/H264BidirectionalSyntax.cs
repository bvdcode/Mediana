// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264BidirectionalSyntax
    {
        public static bool Read<TReader>(ref H264BitReader bits, TReader reader, H264Picture target, H264SliceHeader header,
            H264BidirectionalReferences references, H264PictureOrder order, int x, int y, int type, scoped Span<byte> prediction)
            where TReader : IH264PredictionReader
        {
            if (type == 0)
            {
                H264DirectPrediction.PredictMacroblock(target, header, references, order, x, y, prediction);
                return header.Sequence.Direct8x8Inference;
            }
            int count = H264BPartitionLayout.Count(type);
            H264MacroblockPredictionContext context = H264MacroblockPredictionContext.Create(target, x, y);
            int active0 = context.ActiveReferenceCount(header.ActiveReferencesL0);
            int active1 = context.ActiveReferenceCount(header.ActiveReferencesL1);
            if (count == 1)
            {
                H264BPredictionMode mode = H264BPartitionLayout.Get(type, 0, 0).Mode;
                H264MotionRegion region = H264MotionRegion.Locate(target, x, y, 16, 16);
                int index0 = ReadIndex(ref bits, reader, region, mode, H264ReferenceList.L0, active0);
                int index1 = ReadIndex(ref bits, reader, region, mode, H264ReferenceList.L1, active1);
                H264PartitionMotion past = region.ReadMotion(ref bits, reader, target, H264ReferenceList.L0, index0, 0);
                H264PartitionMotion future = region.ReadMotion(ref bits, reader, target, H264ReferenceList.L1, index1, 0);
                H264BidirectionalPrediction.PredictPartition(target, header, references, order, x, y, 16, 16, past, future, prediction);
                return true;
            }
            Span<H264BMotionPartition> partitions = stackalloc H264BMotionPartition[count];
            Span<H264MotionRegion> regions = stackalloc H264MotionRegion[type == 22 ? 16 : count];
            bool noSmallPartitions = true;
            int used = 0;
            for (int part = 0; part < count; part++)
            {
                int subtype = type == 22 ? reader.ReadSubType(ref bits, H264SliceKind.B) : 0;
                H264BPartition shape = H264BPartitionLayout.Get(type, part, subtype);
                H264MotionRegion area = H264MotionRegion.Locate(target, x + shape.X, y + shape.Y,
                    type == 22 ? 8 : shape.Width, type == 22 ? 8 : shape.Height);
                int subparts = shape.Mode == H264BPredictionMode.Direct
                    ? 0 : area.Subdivide(target, shape.Width, shape.Height, regions[used..]);
                partitions[part] = new(shape.Mode, area, used, subparts);
                used += subparts;
                noSmallPartitions &= shape.Mode switch
                {
                    H264BPredictionMode.Direct => header.Sequence.Direct8x8Inference,
                    H264BPredictionMode.L0 or H264BPredictionMode.L1 or H264BPredictionMode.Bi => subparts == 1,
                    _ => throw new InvalidDataException("Invalid B prediction mode.")
                };
            }

            Span<int> indicesL0 = stackalloc int[count];
            Span<int> indicesL1 = stackalloc int[count];
            ReadReferences(ref bits, reader, partitions, H264ReferenceList.L0, active0, indicesL0);
            ReadReferences(ref bits, reader, partitions, H264ReferenceList.L1, active1, indicesL1);
            Span<(int X, int Y)> differencesL0 = stackalloc (int, int)[used];
            Span<(int X, int Y)> differencesL1 = stackalloc (int, int)[used];
            ReadDifferences(ref bits, reader, partitions, regions, H264ReferenceList.L0, differencesL0);
            ReadDifferences(ref bits, reader, partitions, regions, H264ReferenceList.L1, differencesL1);
            for (int part = 0; part < count; part++)
            {
                ref readonly H264BMotionPartition partition = ref partitions[part];
                if (partition.Mode == H264BPredictionMode.Direct)
                {
                    H264DirectPrediction.Predict(target, header, references, order, partition.Area.X, partition.Area.Y, prediction);
                    continue;
                }
                for (int index = partition.First; index < partition.First + partition.Count; index++)
                {
                    ref readonly H264MotionRegion region = ref regions[index];
                    H264PartitionMotion past = region.Resolve(target, H264ReferenceList.L0, indicesL0[part], part, differencesL0[index]);
                    H264PartitionMotion future = region.Resolve(target, H264ReferenceList.L1, indicesL1[part], part, differencesL1[index]);
                    H264BidirectionalPrediction.PredictPartition(target, header, references, order, region.X, region.Y,
                        region.Width, region.Height, past, future, prediction);
                }
            }
            return noSmallPartitions;
        }

        private static void ReadReferences<TReader>(ref H264BitReader bits, TReader reader,
            scoped ReadOnlySpan<H264BMotionPartition> partitions, H264ReferenceList list, int active, scoped Span<int> indices)
            where TReader : IH264PredictionReader
        {
            for (int part = 0; part < partitions.Length; part++)
            {
                ref readonly H264BMotionPartition partition = ref partitions[part];
                indices[part] = ReadIndex(ref bits, reader, partition.Area, partition.Mode, list, active);
            }
        }

        private static int ReadIndex<TReader>(ref H264BitReader bits, TReader reader, scoped in H264MotionRegion region,
            H264BPredictionMode mode, H264ReferenceList list, int active) where TReader : IH264PredictionReader
        {
            if (!H264BPartitionLayout.Uses(mode, list))
            {
                return -1;
            }
            return active switch
            {
                1 => 0,
                >= 2 and <= 32 => reader.ReadReference(ref bits, list, region, active - 1),
                _ => throw new InvalidDataException("Invalid H.264 B active reference count.")
            };
        }

        private static void ReadDifferences<TReader>(ref H264BitReader bits, TReader reader,
            scoped ReadOnlySpan<H264BMotionPartition> partitions, scoped ReadOnlySpan<H264MotionRegion> regions,
            H264ReferenceList list, scoped Span<(int X, int Y)> differences) where TReader : IH264PredictionReader
        {
            differences.Clear();
            foreach (ref readonly H264BMotionPartition partition in partitions)
            {
                if (!H264BPartitionLayout.Uses(partition.Mode, list))
                {
                    continue;
                }
                for (int index = partition.First; index < partition.First + partition.Count; index++)
                {
                    differences[index] = reader.ReadMotionDifference(ref bits, list, regions[index]);
                }
            }
        }
    }
}
