// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    public partial class H264Encoder
    {
        private readonly H264RateController? rateController;

        public int? TargetBitRate => rateController?.BitRate;

        /// <summary>Changes the rate from the last encoded picture onward, preserving references,
        /// buffer fullness and quantizer history. Requires rate control at creation.</summary>
        public void SetTargetBitRate(int bitsPerSecond)
        {
            Enter();
            try
            {
                EnsureAvailable();
                if (completed)
                {
                    throw new InvalidOperationException("H.264 encoder input has already been completed.");
                }
                if (rateController is null)
                {
                    throw new InvalidOperationException("H.264 rate control was not enabled when creating the encoder.");
                }
                rateController.SetBitRate(bitsPerSecond);
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }
    }
}
