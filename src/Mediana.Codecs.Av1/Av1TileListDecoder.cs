// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Codecs.Av1
{
    /// <summary>Decodes AV1 tile lists against an explicitly supplied sequence of coded anchor pictures.
    /// Submit anchors in index order and prepare the camera header before decoding tile lists.
    /// Input spans are borrowed for the duration of a call. Calls must not overlap.</summary>
    public class Av1TileListDecoder : IDisposable
    {
        private readonly Av1PictureDecoder pictures;
        private readonly List<Av1StoredPicture> anchors = [];
        private Av1FrameHeader? camera;
        private bool disposed;
        private bool faulted;
        private int busy;

        public Av1TileListDecoder(MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            pictures = new(allocator);
        }

        /// <summary>Decodes one sized-OBU temporal unit and retains its final coded picture as the next anchor.</summary>
        public void AddAnchor(ReadOnlySpan<byte> temporalUnit, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable();
                if (camera is not null || anchors.Count == Av1TileListReader.MaximumAnchors)
                {
                    throw new InvalidOperationException("Submit up to 128 AV1 anchors before preparing the camera header.");
                }
                anchors.EnsureCapacity(anchors.Count + 1);
                Av1Picture? anchor = null;
                bool succeeded = false;
                try
                {
                    Av1FrameUnitReader units = new(temporalUnit);
                    while (units.TryRead(out ReadOnlySpan<byte> unit, cancellationToken))
                    {
                        Av1Picture? decoded = pictures.DecodeSelected(unit, out _, cancellationToken);
                        if (decoded is null) { continue; }
                        Av1Picture? previous = anchor;
                        anchor = decoded;
                        previous?.Dispose();
                    }
                    if (anchor is null)
                    {
                        throw new InvalidDataException("The AV1 anchor temporal unit contains no decodable picture.");
                    }
                    anchors.Add(new(anchor));
                    succeeded = true;
                }
                finally
                {
                    faulted = !succeeded;
                    anchor?.Dispose();
                }
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        /// <summary>Reads a sized-OBU camera temporal unit containing the header for subsequent tile lists.</summary>
        public void PrepareCamera(ReadOnlySpan<byte> temporalUnit, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable();
                if (anchors.Count == 0)
                {
                    throw new InvalidOperationException("Submit the AV1 anchors before preparing a camera header.");
                }
                camera = pictures.ReadCameraHeader(temporalUnit, cancellationToken);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        /// <summary>Decodes a sized-OBU tile-list temporal unit into an independently owned frame.</summary>
        public Av1TileListFrame Decode(ReadOnlySpan<byte> temporalUnit, MediaTimestamp? timestamp = null,
            MediaDuration? duration = null, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable();
                if (camera is not Av1FrameHeader prepared)
                {
                    throw new InvalidOperationException("Prepare the AV1 camera header before submitting tile lists.");
                }
                return pictures.DecodeTileList(prepared, temporalUnit, anchors, timestamp, duration, cancellationToken);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public void Dispose()
        {
            Enter();
            try
            {
                disposed = true;
                try { MediaResourceCleanup.DisposeAll([pictures, .. anchors]); }
                finally { anchors.Clear(); }
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted) { throw new InvalidOperationException("The AV1 tile-list decoder requires disposal after an anchor failed to decode."); }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent AV1 tile-list decoder operations are not supported.");
            }
        }
    }
}
