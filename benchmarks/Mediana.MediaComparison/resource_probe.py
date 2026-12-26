# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Measure a child process without inheriting the caller's resident memory."""

from __future__ import annotations

import json
import os
import subprocess
import sys
import time
from pathlib import Path


def resident_bytes(pid: int) -> int:
    """Read the Linux high-water resident size for a live process."""
    try:
        for line in Path(f"/proc/{pid}/status").read_text().splitlines():
            if line.startswith("VmHWM:"):
                return int(line.split()[1]) * 1024
    except (FileNotFoundError, ProcessLookupError):
        return 0
    return 0


def measure(output: Path, arguments: list[str]) -> None:
    """Run one child and persist its exit status and resource usage."""
    child = subprocess.Popen(arguments)
    peak = 0
    while True:
        peak = max(peak, resident_bytes(child.pid))
        finished, status, usage = os.wait4(child.pid, os.WNOHANG)
        if finished != 0:
            peak = max(peak, usage.ru_maxrss * 1024)
            output.write_text(
                json.dumps(
                    {
                        "returncode": os.waitstatus_to_exitcode(status),
                        "cpu_seconds": usage.ru_utime + usage.ru_stime,
                        "peak_rss_bytes": peak,
                    }
                )
                + "\n"
            )
            return
        time.sleep(0.001)


if __name__ == "__main__":
    measure(Path(sys.argv[1]), sys.argv[2:])
