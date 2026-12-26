# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Compare complete framehash streams without retaining decoded video."""

from __future__ import annotations

from collections.abc import Iterator
from fractions import Fraction
from itertools import zip_longest
from pathlib import Path


FRAME_TIME_TOLERANCE = Fraction(1, 1_000_000)


def frames(path: Path) -> Iterator[tuple[Fraction | None, Fraction | None, int, str]]:
    """Read framehash records with exact clocks when available."""
    clock: Fraction | None = None
    with path.open(encoding="utf-8") as stream:
        for line in stream:
            if line.startswith("#tb 0:"):
                clock = Fraction(line.split(":", 1)[1].strip())
            elif line.strip() and not line.startswith("#"):
                parts = [part.strip() for part in line.split(",")]
                if clock is None or len(parts) != 6 or parts[0] != "0":
                    raise ValueError("Expected a single framehash video stream")
                digest = parts[5]
                if len(digest) != 64 or any(
                    c not in "0123456789abcdef" for c in digest
                ):
                    raise ValueError("Expected a SHA-256 frame hash")
                timestamp = None if parts[2] == "N/A" else int(parts[2]) * clock
                duration = None if parts[3] == "N/A" else int(parts[3]) * clock
                yield timestamp, duration, int(parts[4]), digest


def compare_frames(left: Path, right: Path) -> dict[str, int | str]:
    """Check every frame's visible bytes and presentation timing."""
    count = different = timings = unknown_timestamps = unknown_durations = total = 0
    for first, second in zip_longest(frames(left), frames(right)):
        if first is None or second is None:
            raise ValueError("Decoded frame counts differ")
        if first[2] != second[2]:
            raise ValueError("Decoded frame sizes differ")
        different += first[3] != second[3]
        timestamp_missing = first[0] is None or second[0] is None
        unknown_timestamps += timestamp_missing
        duration_missing = first[1] is None or second[1] is None
        unknown_durations += duration_missing
        timings += (not timestamp_missing and not _timings_match(first[0], second[0])) or (
            not duration_missing and not _timings_match(first[1], second[1])
        )
        count += 1
        total += first[2]
    if count == 0:
        raise ValueError("Decoded frame stream is empty")
    return {
        "representation": "native video SHA-256 per frame",
        "frames": count,
        "decoded_bytes": total,
        "different_frame_hashes": different,
        "different_frame_timings": timings,
        "frames_with_unknown_timestamp": unknown_timestamps,
        "frames_with_unknown_duration": unknown_durations,
    }


def _timings_match(first: Fraction | None, second: Fraction | None) -> bool:
    """Treat equivalent frame clocks with sub-microsecond quantization error alike."""
    if first is None or second is None:
        return True
    return abs(first - second) <= FRAME_TIME_TOLERANCE
