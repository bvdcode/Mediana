// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    public class HeifMemoryLifetimeTests
    {
        [Fact]
        public async Task SequentialPreviewsDoNotRetainLargeHeifBuffers()
        {
            string root = "/storage/heic-samples";
            if (!Directory.Exists(root))
            {
                return;
            }

            string[] paths = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Where(path => (path.EndsWith(".heic", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".heif", StringComparison.OrdinalIgnoreCase)) &&
                    !path.Contains("/negative/", StringComparison.Ordinal) && new FileInfo(path).Length <= 1_500_000)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Take(27)
                .ToArray();
            if (paths.Length < 27)
            {
                return;
            }

            long baseline = CollectLiveBytes();
            foreach (string path in paths)
            {
                using (FileStream input = File.OpenRead(path))
                using (MemoryStream output = new())
                {
                    await MediaFile.ExtractFrameAsync(input, output, options: new()
                    {
                        Format = MediaFrameFormat.Jpeg,
                        Quality = 85,
                        MaximumWidth = 2048,
                        MaximumHeight = 2048,
                        BufferBudgetBytes = 256L * 1024 * 1024
                    });
                }
                CollectLiveBytes();
            }

            long retained = CollectLiveBytes();
            Assert.InRange(retained - baseline, 0, 64L * 1024 * 1024);
        }

        private static long CollectLiveBytes()
        {
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            return GC.GetTotalMemory(true);
        }
    }
}
