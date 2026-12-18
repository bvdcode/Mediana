// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;

namespace Mediana.Codecs
{
    internal static class AudioEncoderStorage
    {
        internal static void Release<TWorkspace>(ref AudioFrame? input, ref TWorkspace? workspace,
            Exception? failure = null, MediaPacket? unpublished = null) where TWorkspace : class, IDisposable
        {
            IDisposable?[] resources = [unpublished, input, workspace];
            input = null;
            workspace = null;
            MediaResourceCleanup.DisposeAll(resources.OfType<IDisposable>(), failure);
        }
    }
}
