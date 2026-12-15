// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mp4
{
    internal static class Mp4SyncSampleLookup
    {
        public static int AtOrBefore(Mp4Table? sync, int sample)
        {
            if (sync is null)
            {
                return sample;
            }
            int count = CountBefore(sync, checked(sample + 1));
            return count == 0 ? -1 : checked((int)sync.UInt32(count - 1) - 1);
        }

        public static int CountBefore(Mp4Table sync, int sample)
        {
            int low = 0;
            int high = sync.Count;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (sync.UInt32(middle) <= sample)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }
            return low;
        }
    }
}
