// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Metadata;
using Mediana.Core.Timing;

namespace Mediana.Containers.Mxf
{
    internal record MxfTrackSource(MxfEssence Essence, TimeBase Clock, MediaDuration? Declared,
        uint TrackNumber, MxfElementIndex Elements, IReadOnlyList<MxfLocalSet> Indexes)
    {
        internal static IEnumerable<MxfTrackSource> Read(MxfDirectory directory, List<MediaTag> tags)
        {
            MxfLocalSet material = directory.Sets.FirstOrDefault(set => set.Kind == 0x36)
                ?? throw new InvalidDataException("No MXF material package.");
            foreach (Guid id in material.References(0x4403))
            {
                MxfLocalSet track = directory.Resolve(id);
                if (track.Kind != 0x3b) { continue; }
                MxfLocalSet sequence = directory.Resolve(track.Reference(0x4803));
                if (sequence.Kind != 0x0f) { continue; }
                Guid[] components = sequence.References(0x1001).ToArray();
                if (components.Length == 0) { continue; }
                MxfLocalSet clip = directory.Resolve(components[0]);
                if (clip.Kind == 0x14 && MxfTimecode.Read(clip) is { } timecode) { tags.Add(timecode); }
                if (clip.Kind != 0x11) { continue; }
                string package = clip.Package(0x1101);
                MxfLocalSet? container = directory.Sets.FirstOrDefault(set =>
                    set.Kind == 0x23 && set.Package(0x2701) == package);
                if (container is null) { continue; }
                MxfLocalSet source = directory.Sets.FirstOrDefault(set =>
                    set.Kind == 0x37 && set.Package(0x4401) == package)
                    ?? throw new InvalidDataException("Missing MXF file source package.");
                uint trackId = clip.UInt32(0x1102);
                MxfLocalSet sourceTrack = source.References(0x4403).Select(directory.Resolve)
                    .FirstOrDefault(set => set.Kind == 0x3b && set.UInt32(0x4801) == trackId)
                    ?? throw new InvalidDataException("Missing MXF file source track.");
                uint number = sourceTrack.UInt32(0x4804);
                uint body = container.UInt32(0x3f07);
                MxfElementIndex? elements = directory.Find(body, number);
                if (elements is null) { continue; }
                MxfLocalSet descriptor = directory.Resolve(source.Reference(0x4701));
                if (descriptor.Kind == 0x44)
                {
                    descriptor = descriptor.References(0x3f01).Select(directory.Resolve)
                        .FirstOrDefault(set => set.Has(0x3006) && set.UInt32(0x3006) == trackId)
                        ?? throw new InvalidDataException("Missing MXF subdescriptor for the selected source track.");
                }
                if (!descriptor.Has(0x3203) && !descriptor.Has(0x3d07)) { continue; }
                if (components.Length != 1 || clip.Int64(0x1201) != 0 || sourceTrack.Int64(0x4b02) != 0 || track.Int64(0x4b02) != 0)
                {
                    throw new NotSupportedException("MXF compositions require a single source clip starting at zero.");
                }
                long duration = sequence.Has(0x0202) ? sequence.Int64(0x0202) : -1;
                MediaDuration? declared = duration >= 0 ? new(duration, track.Clock(0x4b01)) : null;
                TimeBase clock = sourceTrack.Clock(0x4b01);
                MxfEssence essence = MxfEssence.Read(descriptor, clock, number);
                elements.ProbeAvc = essence.IsAvc;
                yield return new(essence, clock, declared, number, elements,
                    container.Has(0x3f06) ? directory.Indexes(body, container.UInt32(0x3f06)).ToArray() : []);
            }
        }
    }
}
