// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
namespace Mediana.Containers.Mp4
{
    internal class Mp4FileLayout(MediaBuffer metadata, int movieLength, IReadOnlyList<Mp4MovieFragment> fragments,
        IReadOnlyList<Mp4DataRange> dataRanges, string? majorBrand, bool quickTimeCompatible) : IDisposable
    {
        public MediaBuffer Metadata { get; } = metadata;
        public ReadOnlyMemory<byte> Movie => Metadata.Memory[..movieLength];
        public IReadOnlyList<Mp4MovieFragment> Fragments { get; } = fragments;
        public IReadOnlyList<Mp4DataRange> DataRanges { get; } = dataRanges;
        public string? MajorBrand { get; } = majorBrand;
        public bool QuickTimeCompatible { get; } = quickTimeCompatible;

        public void Dispose()
        {
            Metadata.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
