# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Generate comparison cases for local video corpus tracks using ffprobe."""

from __future__ import annotations

import argparse
import json
import logging
import subprocess
from dataclasses import asdict, dataclass
from hashlib import sha256
from pathlib import Path

from comparison_models import Command, Workload, file_hash

LOGGER = logging.getLogger(__name__)


@dataclass(frozen=True)
class VideoTrack:
    """The reference container stream and native decoded representation."""

    index: int
    codec: str
    profile: str | None
    pixel_format: str
    width: int
    height: int


def inspect_video(path: Path, ffprobe: str, timeout: float) -> list[VideoTrack]:
    """Inspect regular video tracks without opening remote input protocols."""
    result = subprocess.run(
        [
            ffprobe,
            "-v",
            "error",
            "-protocol_whitelist",
            "file,pipe",
            "-select_streams",
            "V",
            "-show_entries",
            "stream=index,codec_name,profile,pix_fmt,width,height",
            "-of",
            "json",
            str(path),
        ],
        capture_output=True,
        text=True,
        timeout=timeout,
        check=True,
    )
    return [
        VideoTrack(
            stream["index"],
            stream.get("codec_name", "unknown"),
            stream.get("profile"),
            stream.get("pix_fmt", ""),
            stream.get("width", 0),
            stream.get("height", 0),
        )
        for stream in json.loads(result.stdout).get("streams", ())
    ]


def video_workload(
    relative: Path,
    track: VideoTrack,
    source: str,
    threads: int,
    fingerprint: str | None = None,
) -> Workload:
    """Create a complete decode and exact native-frame comparison case."""
    key = sha256(f"{relative.as_posix()}\0{track.index}".encode()).hexdigest()
    return Workload(
        id=f"corpus-{key}",
        input=relative.as_posix(),
        output_extension=".framehash",
        description=(
            f"{source} · {relative.as_posix()} · stream {track.index} · {track.codec} "
            f"{track.profile or ''} {track.pixel_format} {track.width}x{track.height}"
        ),
        mediana=Command(
            "mediana_operations",
            ["video-corpus", "{input}", "{output}", str(track.index)],
            {},
            "{output}",
        ),
        alternative=Command(
            "ffmpeg",
            [
                "-nostdin",
                "-v",
                "error",
                "-xerror",
                "-protocol_whitelist",
                "file,pipe",
                "-threads",
                str(threads),
                "-copyts",
                "-noautorotate",
                "-i",
                "{input}",
                "-map",
                f"0:{track.index}",
                "-an",
                "-sn",
                "-dn",
                "-c:v",
                "rawvideo",
                "-pix_fmt",
                track.pixel_format,
                "-noautoscale",
                "-fps_mode",
                "passthrough",
                "-enc_time_base",
                "-1",
                "-threads",
                "1",
                "-f",
                "framehash",
                "-hash",
                "sha256",
                "{output}",
            ],
            {},
            "{output}",
        ),
        input_sha256=fingerprint,
    )


def main() -> None:
    """Probe the selected local inputs and save workloads and probe failures."""
    logging.basicConfig(level=logging.INFO, format="%(message)s")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--inputs", type=Path, required=True)
    parser.add_argument("--glob", action="append", required=True)
    parser.add_argument("--source", required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--ffprobe", default="ffprobe")
    parser.add_argument("--probe-timeout", type=float, default=20)
    parser.add_argument("--threads", type=int, default=2)
    parser.add_argument(
        "--pin-inputs",
        action="store_true",
        help="Record the SHA-256 of each included file",
    )
    args = parser.parse_args()
    if args.threads < 1 or args.probe_timeout <= 0:
        parser.error("Thread count and timeout must be positive")
    inputs = args.inputs.resolve(strict=True)
    paths = sorted(
        {
            path
            for pattern in args.glob
            for path in inputs.glob(pattern)
            if path.is_file() and path.resolve().is_relative_to(inputs)
        }
    )
    if not paths:
        parser.error("No files match the selected corpus patterns")
    workloads: list[Workload] = []
    failures = 0
    with args.output.with_suffix(".inputs.jsonl").open("x", encoding="utf-8") as report:
        for path in paths:
            relative = path.relative_to(inputs)
            try:
                tracks = inspect_video(path, args.ffprobe, args.probe_timeout)
            except (subprocess.CalledProcessError, subprocess.TimeoutExpired) as error:
                failures += 1
                report.write(
                    json.dumps({"path": relative.as_posix(), "error": str(error)})
                    + "\n"
                )
                continue
            usable = [
                track
                for track in tracks
                if track.pixel_format and track.width > 0 and track.height > 0
            ]
            fingerprint = file_hash(path) if usable and args.pin_inputs else None
            workloads.extend(
                video_workload(relative, track, args.source, args.threads, fingerprint)
                for track in usable
            )
            report.write(
                json.dumps(
                    {
                        "path": relative.as_posix(),
                        "tracks": [asdict(track) for track in tracks],
                    }
                )
                + "\n"
            )
    if not workloads:
        parser.error("No video tracks could be prepared; see the probe report")
    with args.output.open("x", encoding="utf-8") as stream:
        json.dump([asdict(case) for case in workloads], stream, indent=2)
        stream.write("\n")
    LOGGER.info(
        "%d tracks from %d files; %d probe failures",
        len(workloads),
        len(paths),
        failures,
    )


if __name__ == "__main__":
    main()
