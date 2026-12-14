// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.MpegTs
{
    /// <summary>Controls when a program or transport stream is traversed.</summary>
    public enum MpegSystemsReadMode
    {
        /// <summary>Scan the complete input, including picture and audio frame indexing for program streams.</summary>
        Complete,

        /// <summary>Discover streams in the opening data and deliver PES payloads sequentially on demand.
        /// Later stream additions, complete packet statistics, duration and indexed seeking are unavailable.</summary>
        Progressive
    }
}
