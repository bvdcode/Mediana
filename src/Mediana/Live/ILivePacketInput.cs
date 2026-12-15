// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;

namespace Mediana
{
    internal interface ILivePacketInput : IContainerReader, IDisposable
    {
        long Received { get; }
    }
}
