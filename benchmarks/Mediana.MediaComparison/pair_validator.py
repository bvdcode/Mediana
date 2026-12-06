# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Validate distinct complete outputs and reuse proof for byte-identical repeats."""

from __future__ import annotations

import json
import logging
import subprocess
import sys
from pathlib import Path

from comparison_models import MeasuredOutput

LOGGER = logging.getLogger(__name__)


class PairValidator:
    """Cache comparisons only within a run with one immutable input per case."""

    def __init__(
        self, directory: Path, timeout: float, require_identical_frames: bool = False
    ) -> None:
        self.directory: Path = directory
        self.timeout: float = timeout
        self.require_identical_frames: bool = require_identical_frames
        self.command: tuple[str, str] = (
            sys.executable,
            str(Path(__file__).with_name("validate_outputs.py")),
        )
        self._verified: dict[
            tuple[str, str, str, tuple[int, ...]],
            tuple[int, dict[str, int | float | str]],
        ] = {}

    def check_available(self) -> None:
        """Load the validation process and its dependencies before timing any work."""
        checked = subprocess.run(
            [*self.command, "--help"],
            check=False,
            capture_output=True,
            text=True,
            timeout=self.timeout,
        )
        if checked.returncode != 0:
            detail = checked.stderr.strip().splitlines()
            message = detail[-1] if detail else f"exit status {checked.returncode}"
            raise ValueError(f"Output validator is unavailable: {message}")

    def compare(
        self,
        case: str,
        repetition: int,
        source: Path,
        outputs: dict[str, MeasuredOutput],
        reference_pcm_order: tuple[int, ...] = (),
    ) -> dict[str, int | float | str]:
        """Fingerprint every output; compute sample metrics once per distinct pair."""
        left, right = outputs["mediana"], outputs["alternative"]
        key = (
            case,
            left.measurement.output_sha256,
            right.measurement.output_sha256,
            reference_pcm_order,
        )
        cached = self._verified.get(key)
        if cached is not None:
            origin, samples = cached
            return samples | {
                "validation_method": "identical complete output fingerprints",
                "source_validation_repetition": origin,
            }
        arguments = [
            *self.command,
            str(left.path),
            str(right.path),
            "--source",
            str(source),
        ]
        if reference_pcm_order:
            arguments.extend(["--reference-pcm-order", *map(str, reference_pcm_order)])
        checked = subprocess.run(
            arguments,
            check=False,
            capture_output=True,
            text=True,
            timeout=self.timeout,
        )
        if checked.returncode != 0:
            LOGGER.error("%s sample validation failed", case)
            (self.directory / f"{case}-{repetition}-validation.log").write_text(
                checked.stderr, encoding="utf-8"
            )
            return {"validation_succeeded": False, "exit_code": checked.returncode}
        samples = {"validation_succeeded": True, **json.loads(checked.stdout)}
        if self.require_identical_frames and left.path.suffix == ".framehash":
            samples["validation_succeeded"] = (
                samples["different_frame_hashes"] == 0
                and samples["different_frame_timings"] == 0
                and samples["frames_with_unknown_timestamp"] == 0
                and samples["frames_with_unknown_duration"] == 0
            )
        self._verified[key] = (repetition, samples)
        return samples | {
            "validation_method": "complete output comparison",
            "source_validation_repetition": repetition,
        }
