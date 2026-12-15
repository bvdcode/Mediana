// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264InterPrediction
    {
        public static void ReconstructSkip(H264Picture target, H264SliceHeader header, IReadOnlyList<H264ReferencePicture?> references,
            int x, int y, scoped Span<byte> prediction)
        {
            (int motionX, int motionY) = H264MotionPrediction.Skip(target, x, y);
            if ((motionX | motionY) == 0 && FindAlignedReference(target, header, references,
                H264MacroblockPredictionContext.Create(target, x, y).Structure) is H264Picture reference)
            {
                target.WriteStationarySkip(reference, x, y);
                return;
            }
            PredictPartition(target, header, references, x, y, 16, 16, 0, motionX, motionY, prediction);
            target.WriteInterPrediction(x, y, prediction);
        }

        internal static void PredictSkip(H264Picture target, H264SliceHeader header, IReadOnlyList<H264ReferencePicture?> references,
            int x, int y, scoped Span<byte> prediction)
        {
            (int motionX, int motionY) = H264MotionPrediction.Skip(target, x, y);
            PredictPartition(target, header, references, x, y, 16, 16, 0, motionX, motionY, prediction);
        }

        internal static H264Picture? FindStationaryReference(H264Picture target, H264SliceHeader header,
            IReadOnlyList<H264ReferencePicture?> references)
        {
            // Consecutive MBAFF addresses follow pairs, not a horizontal run.
            return target.Layout.MacroblockAdaptiveFrameField ? null : FindAlignedReference(target, header, references, target.Structure);
        }

        private static H264Picture? FindAlignedReference(H264Picture target, H264SliceHeader header,
            IReadOnlyList<H264ReferencePicture?> references, H264PictureStructure view)
        {
            if (references.Count == 0 || references[0] is not H264ReferencePicture previous
                || previous.Companion is not null || previous.Structure != view || previous.Picture.Structure != target.Structure
                || !ReferenceEquals(target.Sequence, previous.Picture.Sequence)
                || (header.Weights is not null && !header.Weights.IsIdentity(0)))
            {
                return null;
            }
            return previous.Picture;
        }

        public static bool Read<TReader>(ref H264BitReader bits, TReader reader, H264Picture target, H264SliceHeader header,
            IReadOnlyList<H264ReferencePicture?> references, int x, int y, int type, scoped Span<byte> prediction)
            where TReader : IH264PredictionReader
        {
            H264MacroblockPredictionContext context = H264MacroblockPredictionContext.Create(target, x, y);
            int activeCount = context.ActiveReferenceCount(header.ActiveReferencesL0);
            if (type == 0)
            {
                H264MotionRegion region = H264MotionRegion.Locate(target, x, y, 16, 16);
                int index = activeCount > 1 ? reader.ReadReference(ref bits, H264ReferenceList.L0, region, activeCount - 1) : 0;
                H264PartitionMotion motion = region.ReadMotion(ref bits, reader, target, H264ReferenceList.L0, index, 0);
                PredictMotion(target, header, references, region, motion, prediction);
                return true;
            }
            int partitions = type switch
            {
                1 or 2 => 2,
                3 or 4 => 4,
                _ => throw new InvalidDataException("Invalid H.264 P macroblock type.")
            };
            Span<H264MotionRegion> areas = stackalloc H264MotionRegion[partitions];
            Span<int> subtypes = stackalloc int[partitions];
            Span<int> indices = stackalloc int[partitions];
            (int areaWidth, int areaHeight) = Size(type, 0);
            for (int part = 0; part < partitions; part++)
            {
                (int partX, int partY) = Position(x, y, type, part);
                areas[part] = H264MotionRegion.Locate(target, partX, partY, areaWidth, areaHeight);
                subtypes[part] = partitions == 4 ? reader.ReadSubType(ref bits, H264SliceKind.P) : 0;
            }
            for (int part = 0; part < partitions; part++)
            {
                ref readonly H264MotionRegion area = ref areas[part];
                indices[part] = type != 4 && activeCount > 1
                    ? reader.ReadReference(ref bits, H264ReferenceList.L0, area, activeCount - 1) : 0;
                target.SetReference(H264ReferenceList.L0, area.X, area.Y, area.Width, area.Height, indices[part]);
            }

            Span<H264MotionRegion> regions = stackalloc H264MotionRegion[4];
            bool noSmallPartitions = true;
            for (int part = 0; part < partitions; part++)
            {
                (int width, int height) = Size(type, subtypes[part]);
                int count = areas[part].Subdivide(target, width, height, regions);
                noSmallPartitions &= count == 1;
                foreach (ref readonly H264MotionRegion region in regions[..count])
                {
                    H264PartitionMotion motion = region.ReadMotion(ref bits, reader, target, H264ReferenceList.L0, indices[part], part);
                    PredictMotion(target, header, references, region, motion, prediction);
                }
            }
            return noSmallPartitions;
        }

        private static (int Width, int Height) Size(int type, int subtype) => type switch
        {
            1 => (16, 8),
            2 => (8, 16),
            3 or 4 => subtype switch
            {
                0 => (8, 8),
                1 => (8, 4),
                2 => (4, 8),
                3 => (4, 4),
                _ => throw new InvalidDataException("Invalid H.264 P sub-macroblock type.")
            },
            _ => throw new InvalidDataException("Invalid H.264 P macroblock type.")
        };

        private static (int X, int Y) Position(int x, int y, int type, int part) => type switch
        {
            1 => (x, y + part * 8),
            2 => (x + part * 8, y),
            3 or 4 => (x + part % 2 * 8, y + part / 2 * 8),
            _ => throw new InvalidDataException("Invalid H.264 P macroblock type.")
        };

        private static void PredictMotion(H264Picture target, H264SliceHeader header,
            IReadOnlyList<H264ReferencePicture?> references, in H264MotionRegion region, H264PartitionMotion motion, Span<byte> prediction)
        {
            if (motion.X is < short.MinValue or > short.MaxValue || motion.Y is < short.MinValue or > short.MaxValue)
            {
                throw new InvalidDataException("The H.264 motion vector exceeds its supported range.");
            }
            PredictPartition(target, header, references, region.X, region.Y, region.Width, region.Height,
                motion.ReferenceIndex, motion.X, motion.Y, prediction);
        }

        private static void PredictPartition(H264Picture target, H264SliceHeader header,
            IReadOnlyList<H264ReferencePicture?> references, int x, int y, int width, int height,
            int referenceIndex, int motionX, int motionY, Span<byte> prediction)
        {
            if ((uint)referenceIndex >= (uint)references.Count || references[referenceIndex] is not H264ReferencePicture reference)
            {
                throw new InvalidDataException("The H.264 partition uses an unavailable reference picture.");
            }
            target.SetMotion(H264ReferenceList.L0, x, y, width, height, referenceIndex, motionX, motionY);
            H264MacroblockPredictionContext context = H264MacroblockPredictionContext.Create(target, x, y);
            Span<byte> scratch = width == 16 ? [] : stackalloc byte[target.LumaMacroblockBytes];
            for (int plane = 0; plane < target.PlaneCount; plane++)
            {
                H264PredictionPartition partition = new(target, plane, x, y, width, height, prediction);
                Span<byte> samples = partition.PackedSamples(scratch);
                H264PredictionBlock.Read(reference, context.Structure, plane, context.X, context.Y, width, height, motionX, motionY, samples);
                header.Weights?.Apply(context.WeightIndex(referenceIndex), plane, samples, target.Sequence.LumaBitDepth);
                partition.Complete(samples);
            }
        }
    }
}
