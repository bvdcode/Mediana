// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana.OperationComparison
{
    internal static class PacketComparison
    {
        internal static async Task RunAsync(string input, string destination, IContainerReaderFactory factory, bool reportTimestamps = false)
        {
            MediaBufferAllocator allocator = new(64 * 1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(input));
            await using IContainerReader reader = await factory.OpenAsync(source, allocator);
            await using FileStream output = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, FileOptions.Asynchronous);
            await using StreamWriter? report = reportTimestamps ? new(output, leaveOpen: true) { NewLine = "\n" } : null;
            TimeBase clock = report is null ? default : reader.Streams.Single().TimeBase;
            long packets = 0;
            while (await reader.ReadPacketAsync() is MediaPacket packet)
            {
                using (packet)
                {
                    if (report is null)
                    {
                        await output.WriteAsync(packet.Data);
                    }
                    else
                    {
                        if (packet.PresentationTime is not MediaTimestamp timestamp || timestamp.TimeBase != clock)
                        {
                            throw new InvalidDataException("The packet requires a known presentation timestamp on the container clock.");
                        }
                        string digest = Convert.ToHexStringLower(SHA256.HashData(packet.Data.Span));
                        await report.WriteLineAsync(FormattableString.Invariant($"{timestamp.Value},{packet.Data.Length},SHA256:{digest}"));
                    }
                    packets++;
                }
            }
            if (report is not null)
            {
                await report.WriteLineAsync(FormattableString.Invariant($"{clock.Numerator}/{clock.Denominator}"));
            }
            await reader.DisposeAsync();
            if (packets == 0 || allocator.AllocatedBytes != 0)
            {
                throw new InvalidDataException("Empty packet sequence or retained storage.");
            }
            await Console.Out.WriteLineAsync($"packets={packets}; eof=true; retained_bytes=0");
        }
    }
}
