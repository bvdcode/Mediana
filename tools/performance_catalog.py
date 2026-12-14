# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Validate representative workloads and render their comparison table."""

from __future__ import annotations

import csv
import math
import re
from dataclasses import dataclass
from pathlib import Path

PERFORMANCE_PAGES = {
    "streaming.md": {"streaming"},
    "streaming-heavy.md": set(),
    "streaming-optimizations.md": set(),
    "containers.md": set(),
    "video.md": {"video-codec"},
    "video-avc.md": set(),
    "video-avc-annexb.md": set(),
    "video-av1.md": set(),
    "video-av1-profiles.md": set(),
    "video-intra.md": set(),
    "video-mpeg.md": set(),
    "video-vpx.md": set(),
    "video-encoding.md": set(),
    "audio.md": {"audio-codec"},
    "images.md": {"image-codec", "vector-animation"},
    "rendering.md": set(),
}

VIDEO_DECODE_PAGES = {
    "AV1": "video-av1.md",
    "DNxHD": "video-intra.md",
    "DNxHR": "video-intra.md",
    "DV": "video-intra.md",
    "FFV1": "video-intra.md",
    "H.264 / AVC": "video-avc.md",
    "HuffYUV": "video-intra.md",
    "FFVHUFF": "video-intra.md",
    "Lagarith": "video-intra.md",
    "Motion JPEG": "video-intra.md",
    "Motion JPEG 2000": "video-intra.md",
    "MPEG-1 Video": "video-mpeg.md",
    "MPEG-2 Video": "video-mpeg.md",
    "MPEG-4 Visual": "video-mpeg.md",
    "ProRes": "video-intra.md",
    "Ut Video": "video-intra.md",
    "VP8": "video-vpx.md",
    "VP9": "video-vpx.md",
}

AV1_EXTENDED_VARIANTS = {"av1-high", "av1-professional", "av1-scalable"}


@dataclass(frozen=True)
class Comparison:
    """Link format variants to representative whole-operation workloads."""

    id: str
    format_ids: str
    operation: str
    workload: str
    alternative: str
    track: str
    report: str


@dataclass(frozen=True)
class Result:
    """Store medians from one identified pair of measurement series."""

    case: str
    alternative_elapsed_seconds: str
    alternative_cpu_seconds: str
    alternative_peak_rss_bytes: str
    mediana_elapsed_seconds: str
    mediana_cpu_seconds: str
    mediana_peak_rss_bytes: str
    report: str
    quality: str
    cpu_model: str


def load_comparisons(path: Path, identifiers: set[str]) -> list[Comparison]:
    """Reject unknown format links, duplicate cases and missing report files."""
    with path.open(encoding="utf-8", newline="") as stream:
        cases = [Comparison(**row) for row in csv.DictReader(stream)]
    if len(cases) != len({item.id for item in cases}):
        raise ValueError("Duplicate comparison ID")
    for item in cases:
        if not re.fullmatch(r"[a-z0-9]+(?:-[a-z0-9]+)*", item.id):
            raise ValueError(f"Invalid comparison ID: {item.id}")
        if set(item.format_ids.split(";")) - identifiers:
            raise ValueError(f"Unknown comparison format: {item.id}")
        if item.operation not in {
            "read",
            "decode",
            "render",
            "encode",
            "write",
            "process",
        }:
            raise ValueError(f"Invalid comparison operation: {item.id}")
        if (
            item.track not in {"ordinary", "heavy"}
            or not item.workload
            or not item.alternative
        ):
            raise ValueError(f"Invalid comparison scope: {item.id}")
        if item.report and not (path.parent / item.report).is_file():
            raise ValueError(f"Missing comparison report: {item.id}")
    return cases


def load_results(path: Path, cases: list[Comparison]) -> dict[str, Result]:
    """Check that numerical summaries belong to known cases and linked reports."""
    with path.open(encoding="utf-8", newline="") as stream:
        rows = [Result(**row) for row in csv.DictReader(stream)]
    if len(rows) != len({item.case for item in rows}):
        raise ValueError("Duplicate measured case")
    identifiers = {item.id for item in cases}
    for item in rows:
        if (
            item.case not in identifiers
            or not (path.parent / item.report).is_file()
            or not item.quality.strip()
        ):
            raise ValueError(f"Unknown measured case or missing report: {item.case}")
        if not item.cpu_model.strip():
            raise ValueError(f"Missing CPU model: {item.case}")
        for engine in ("alternative", "mediana"):
            for metric in ("elapsed_seconds", "cpu_seconds", "peak_rss_bytes"):
                value = float(getattr(item, f"{engine}_{metric}"))
                if not math.isfinite(value) or value <= 0:
                    raise ValueError(
                        f"Invalid measurement: {item.case}/{engine}/{metric}"
                    )
    return {item.case: item for item in rows}


def escape(value: str) -> str:
    """Escape Markdown table delimiters."""
    return value.replace("|", "\\|").replace("\n", " ")


def metrics(result: Result, engine: str) -> str:
    """Show CPU time, elapsed time and peak resident memory."""
    cpu = float(getattr(result, f"{engine}_cpu_seconds")) * 1000
    elapsed = float(getattr(result, f"{engine}_elapsed_seconds")) * 1000
    memory = float(getattr(result, f"{engine}_peak_rss_bytes")) / 1_000_000
    return f"{cpu:,.0f} ms / {elapsed:,.0f} ms / {memory:.0f} MB"


def percent_change(result: Result, metric: str) -> str:
    """Show Mediana's relative change from the named reference."""
    reference = float(getattr(result, f"alternative_{metric}"))
    measured = float(getattr(result, f"mediana_{metric}"))
    change = round(100 * (measured - reference) / reference, 1)
    return f"{change:+.1f}%" if change else "0.0%"


def group_comparisons(
    cases: list[Comparison],
    format_kinds: dict[str, str],
    format_names: dict[str, str],
) -> dict[str, list[Comparison]]:
    """Route each workload to its primary category, including mixed-format cases."""
    groups: dict[str, list[Comparison]] = {page: [] for page in PERFORMANCE_PAGES}
    for item in cases:
        formats = item.format_ids.split(";")
        kinds = {format_kinds[identifier] for identifier in formats}
        kinds -= {"container", "framing"}
        page = next(
            (
                name
                for name, page_kinds in PERFORMANCE_PAGES.items()
                if kinds & page_kinds
            ),
            "rendering.md" if kinds else "containers.md",
        )
        if page == "streaming.md":
            if item.alternative.partition(" ")[0] == "Mediana":
                page = "streaming-optimizations.md"
            elif item.track == "heavy":
                page = "streaming-heavy.md"
        if page == "video.md":
            if item.operation == "encode":
                page = "video-encoding.md"
            elif item.operation == "decode":
                codec_pages = {
                    VIDEO_DECODE_PAGES.get(format_names[identifier], "video.md")
                    for identifier in formats
                    if format_kinds[identifier] == "video-codec"
                }
                if len(codec_pages) == 1:
                    page = codec_pages.pop()
                    if page == "video-avc.md" and "avc-annexb" in formats:
                        page = "video-avc-annexb.md"
                    elif page == "video-av1.md" and AV1_EXTENDED_VARIANTS.intersection(
                        formats
                    ):
                        page = "video-av1-profiles.md"
        groups[page].append(item)
    return groups


def render_performance(
    document: str,
    cases: list[Comparison],
    results: dict[str, Result],
    implementation: dict[tuple[str, str], str],
) -> str:
    """Replace the comparison table while retaining its methodology text."""
    start = "<!-- comparisons:start -->"
    end = "<!-- comparisons:end -->"
    if document.count(start) != 1 or document.count(end) != 1:
        raise ValueError("Performance table markers are missing or duplicated")
    prefix, remainder = document.split(start)
    _, suffix = remainder.split(end)
    lines = [
        (
            "| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | "
            "Reference CPU / elapsed / peak RSS | "
            "Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |"
        ),
        "| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |",
    ]
    for item in cases:
        states = {
            implementation[key]
            for identifier in item.format_ids.split(";")
            if (key := (identifier, item.operation)) in implementation
        }
        if len(states) > 1:
            coverage = "Partial"
        else:
            coverage = next(iter(states), "—").capitalize()
        result = results.get(item.id)
        if result is not None:
            reference_metrics = metrics(result, "alternative")
            mediana_metrics = metrics(result, "mediana")
            elapsed_change = percent_change(result, "elapsed_seconds")
            cpu_change = percent_change(result, "cpu_seconds")
            cpu_model = result.cpu_model
            evidence = f"[Measurements]({result.report}) · {result.quality}"
        else:
            reference_metrics = mediana_metrics = "—"
            elapsed_change = cpu_change = "—"
            cpu_model = "—"
            evidence = (
                f"[Related measurements]({item.report}); target run open"
                if item.report
                else "Target run open"
            )
        values = [
            f'<a id="{item.id}"></a>`{item.id}`',
            f"{item.operation}: {item.workload}",
            coverage,
            item.track,
            item.alternative,
            cpu_model,
            reference_metrics,
            mediana_metrics,
            elapsed_change,
            cpu_change,
            evidence,
        ]
        lines.append("| " + " | ".join(escape(value) for value in values) + " |")
    return prefix + start + "\n\n" + "\n".join(lines) + "\n\n" + end + suffix
