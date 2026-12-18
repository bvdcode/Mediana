// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;

namespace Mediana.Cli
{
    /// <summary>Translates the supported single-input FFmpeg MP4 options into ordinary Mediana conversion arguments.</summary>
    internal static class FfmpegMp4Arguments
    {
        public static string[] Normalize(string[] args, out bool usesLibx264Name)
        {
            usesLibx264Name = false;
            if (!UsesOutputOptions(args)) { return args; }

            List<string> command = [];
            List<string> maps = [];
            Dictionary<string, string> options = new(StringComparer.Ordinal);
            string? input = null;
            string? output = null;
            for (int index = 0; index < args.Length; index++)
            {
                string argument = args[index];
                switch (argument)
                {
                    case "-i" or "--input":
                        if (input is not null) { throw new ArgumentException("MP4 conversion accepts one input."); }
                        input = ReadValue(args, ref index);
                        break;
                    case "-map":
                        maps.Add(ReadValue(args, ref index));
                        break;
                    case "-y" or "--yes" or "--overwrite" or "--no-color":
                        command.Add(argument);
                        break;
                    case "--log-level":
                        command.Add(argument);
                        command.Add(ReadValue(args, ref index));
                        break;
                    case "-c" or "-c:v" or "-c:a" or "-crf" or "-b:a" or "-profile:a" or "-pix_fmt" or "-movflags":
                        if (!options.TryAdd(argument, ReadValue(args, ref index)))
                        { throw new ArgumentException($"Specify '{argument}' once per output."); }
                        break;
                    default:
                        if (argument.StartsWith('-')) { throw new ArgumentException($"Unsupported MP4 option '{argument}'."); }
                        if (output is not null) { throw new ArgumentException("MP4 conversion accepts one output."); }
                        output = argument;
                        break;
                }
            }
            if (input is null || output is null || !Path.GetExtension(output).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            { throw new ArgumentException("FFmpeg-style MP4 conversion requires -i input and an .mp4 output."); }
            command.AddRange(["-i", input, output]);
            if (options.Remove("-movflags", out string? flags) && flags is not ("+faststart" or "faststart"))
            { throw new ArgumentException("The supported MP4 movie flag is +faststart."); }

            if (options.Remove("-c", out string? codec))
            {
                if (codec != "copy" || maps is not ["0"] || options.Count != 0)
                { throw new ArgumentException("Whole-file MP4 copy requires -map 0 -c copy without encoding options."); }
                command.AddRange(["--video-codec", "Copy"]);
                return command.ToArray();
            }

            bool videoOnly = maps is ["0:V:0"];
            if (!videoOnly && maps is not ["0:V:0", "0:a?"])
            { throw new ArgumentException("Select -map 0:V:0, optionally followed by -map 0:a?."); }
            if (!options.TryGetValue("-c:v", out string? video) || video is not ("libx264" or "h264"))
            { throw new ArgumentException("MP4 video encoding accepts -c:v libx264 or -c:v h264."); }
            usesLibx264Name = video == "libx264";
            RequireValue(options, "-pix_fmt", "yuv420p");
            RequireValue(options, "-profile:a", "aac_low");
            RequireValue(options, "-c:a", "aac");
            command.AddRange(["--video-codec", "H264"]);
            if (videoOnly) { command.Add("--video-only"); }
            if (options.TryGetValue("-crf", out string? quality))
            {
                if (!int.TryParse(quality, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value > 51)
                { throw new ArgumentException("The managed H.264 quality setting must be an integer from 0 through 51."); }
                command.AddRange(["--video-quality", quality]);
            }
            if (options.TryGetValue("-b:a", out string? rate))
            {
                int bitRate = ParseBitRate(rate);
                if (!videoOnly) { command.AddRange(["--audio-bit-rate", bitRate.ToString(CultureInfo.InvariantCulture)]); }
            }
            return command.ToArray();
        }

        private static bool UsesOutputOptions(string[] args)
        {
            if (args.Length == 0 || !args[0].StartsWith('-') || CliHelp.IsRequested(args)) { return false; }
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-map" or "-c" or "-c:v" or "-c:a" or "-crf" or "-b:a" or "-profile:a" or "-pix_fmt" or "-movflags":
                        return true;
                    case "--":
                        return false;
                    case "-y" or "--yes" or "--overwrite" or "--no-color" or "--video-only" or "--animate":
                        break;
                    default:
                        if (args[i].StartsWith('-')) { i++; }
                        break;
                }
            }
            return false;
        }

        private static string ReadValue(string[] args, ref int index)
        {
            if (index + 1 >= args.Length || args[index + 1].StartsWith('-'))
            { throw new ArgumentException($"Option '{args[index]}' requires a value."); }
            return args[++index];
        }

        private static void RequireValue(Dictionary<string, string> options, string option, string supported)
        {
            if (options.TryGetValue(option, out string? value) && value != supported)
            { throw new ArgumentException($"The supported value for {option} is {supported}."); }
        }

        private static int ParseBitRate(string text)
        {
            bool kilo = text.EndsWith('k') || text.EndsWith('K');
            ReadOnlySpan<char> number = kilo ? text.AsSpan(..^1) : text.AsSpan();
            int scale = kilo ? 1000 : 1;
            if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int rate) || rate <= 0 || rate > int.MaxValue / scale)
            { throw new ArgumentException("Supply a positive audio bitrate in bits/s or kbit/s, for example -b:a 128k."); }
            return rate * scale;
        }
    }
}
