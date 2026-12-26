# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Validate whole AVC/AAC transport outputs without storing decoded media."""

from __future__ import annotations

import hashlib
import json
import re
import subprocess
import tempfile
from dataclasses import dataclass
from fractions import Fraction
from pathlib import Path


@dataclass(frozen=True)
class VideoTimeline:
    """Packet clocks for a single video stream, with PTS in presentation order."""

    width: int
    height: int
    time_base: Fraction
    pts: tuple[int, ...]
    dts: tuple[int, ...]
    payload_bytes: int


def read_video_timeline(path: Path) -> VideoTimeline:
    """Inspect every video packet while the full output is still available."""
    process = subprocess.run(
        [
            "ffprobe",
            "-v",
            "error",
            "-select_streams",
            "v:0",
            "-show_packets",
            "-show_streams",
            "-show_entries",
            "packet=pts,dts,size:stream=width,height,time_base",
            "-of",
            "json",
            str(path),
        ],
        check=True,
        capture_output=True,
        text=True,
    )
    value = json.loads(process.stdout)
    streams, packets = value.get("streams", []), value.get("packets", [])
    if len(streams) != 1 or not packets or any("pts" not in packet for packet in packets):
        raise ValueError("Expected one video stream with complete presentation timestamps")
    stream = streams[0]
    return VideoTimeline(
        int(stream["width"]),
        int(stream["height"]),
        Fraction(stream["time_base"]),
        tuple(sorted(int(packet["pts"]) for packet in packets)),
        tuple(int(packet["dts"]) for packet in packets if "dts" in packet),
        sum(int(packet["size"]) for packet in packets),
    )


def compare_video_timing(
    source: VideoTimeline, candidate: VideoTimeline
) -> dict[str, str]:
    """Require monotonic output DTS and quantify shifts after removing the mux start."""
    if len(candidate.pts) != len(source.pts):
        raise ValueError("Encoded access-unit counts differ from source pictures")
    if len(candidate.dts) != len(candidate.pts) or any(
        before >= after for before, after in zip(candidate.dts, candidate.dts[1:])
    ):
        raise ValueError("Encoded video lacks strictly increasing decode timestamps")
    source_origin, candidate_origin = source.pts[0], candidate.pts[0]
    deviation = max(
        abs(
            (actual - candidate_origin) * candidate.time_base
            - (expected - source_origin) * source.time_base
        )
        for expected, actual in zip(source.pts, candidate.pts, strict=True)
    )
    return {
        "first_pts_seconds": str(candidate_origin * candidate.time_base),
        "max_relative_pts_deviation_seconds": str(deviation),
    }


def probe(path: Path, selector: str) -> list[dict[str, str | int]]:
    """Read explicit codec, geometry and parsed-packet counters from ffprobe."""
    process = subprocess.run(
        [
            "ffprobe",
            "-v",
            "error",
            "-select_streams",
            selector,
            "-count_packets",
            "-show_entries",
            "stream=codec_name,width,height,nb_read_packets",
            "-of",
            "json",
            str(path),
        ],
        check=True,
        capture_output=True,
        text=True,
    )
    value = json.loads(process.stdout)
    streams: list[dict[str, str | int]] = value["streams"]
    return streams


def video_quality(
    source: Path, candidate: Path, stats: Path, expected: int
) -> tuple[str, float, int]:
    """Measure PSNR and SSIM by presentation order after decoding each input once."""
    ssim_stats = stats.with_name(f"{stats.stem}-ssim.txt")
    graph = (
        "[0:v:0]settb=1/1,setpts=N,split[psnr_ref][ssim_ref];"
        "[1:v:0]settb=1/1,setpts=N,split[psnr_test][ssim_test];"
        f"[psnr_ref][psnr_test]psnr=stats_file={stats}:shortest=1:repeatlast=0[p];"
        f"[ssim_ref][ssim_test]ssim=stats_file={ssim_stats}:shortest=1:repeatlast=0[s]"
    )
    process = subprocess.run(
        [
            "ffmpeg",
            "-nostdin",
            "-nostats",
            "-v",
            "info",
            "-xerror",
            "-threads",
            "2",
            "-i",
            str(source),
            "-threads",
            "2",
            "-i",
            str(candidate),
            "-filter_complex_threads",
            "2",
            "-filter_complex",
            graph,
            "-map",
            "[p]",
            "-map",
            "[s]",
            "-an",
            "-fps_mode",
            "passthrough",
            "-threads",
            "2",
            "-f",
            "null",
            "-",
        ],
        check=True,
        capture_output=True,
        text=True,
    )
    frames = differences = 0
    with stats.open(encoding="utf-8") as stream:
        for line in stream:
            values = dict(part.split(":", 1) for part in line.split())
            differences += values["psnr_avg"] != "inf"
            frames += 1
    with ssim_stats.open(encoding="utf-8") as stream:
        ssim_frames = sum(1 for _ in stream)
    if frames != expected or ssim_frames != expected:
        raise ValueError(
            f"Incomplete quality comparison: expected {expected} frames, "
            f"measured {frames} for PSNR and {ssim_frames} for SSIM"
        )
    psnr = re.search(r"PSNR .* average:([0-9.inf]+)", process.stderr)
    ssim = re.search(r"SSIM .* All:(-?[0-9.]+)", process.stderr)
    if psnr is None or ssim is None:
        raise ValueError("Missing complete-stream quality summary")
    return psnr[1], float(ssim[1]), differences


def audio_hash(path: Path) -> str:
    """Fingerprint every copied AAC access unit with canonical ADTS headers."""
    with tempfile.TemporaryFile() as errors, subprocess.Popen(
        [
            "ffmpeg",
            "-nostdin",
            "-v",
            "error",
            "-xerror",
            "-i",
            str(path),
            "-map",
            "0:a:0",
            "-c:a",
            "copy",
            "-f",
            "adts",
            "-",
        ],
        stdout=subprocess.PIPE,
        stderr=errors,
    ) as process:
        if process.stdout is None:
            raise RuntimeError("Missing access-unit stream")
        digest = hashlib.sha256()
        while chunk := process.stdout.read(1024 * 1024):
            digest.update(chunk)
        if process.wait() != 0:
            errors.seek(0)
            raise RuntimeError(errors.read().decode("utf-8"))
        return digest.hexdigest()


def compare_media(
    left: Path, right: Path, source: Path
) -> dict[str, int | float | str]:
    """Check frame clocks, decoded quality and preservation of copied audio."""
    original = read_video_timeline(source)
    expected = len(original.pts)
    metrics: dict[str, int | float | str] = {
        "frames": expected,
        "width": original.width,
        "height": original.height,
        "representation": "full video decode; source PSNR and SSIM by frame order; packet clocks; copied AAC access units",
    }
    with tempfile.TemporaryDirectory() as directory:
        for engine, candidate in (("mediana", left), ("alternative", right)):
            video = read_video_timeline(candidate)
            if (video.width, video.height) != (original.width, original.height):
                raise ValueError("Encoded dimensions differ from the source")
            for field, setting in compare_video_timing(original, video).items():
                metrics[f"{engine}_{field}"] = setting
            metrics[engine + "_video_payload_bytes"] = video.payload_bytes
            psnr, ssim, differences = video_quality(
                source, candidate, Path(directory) / (engine + ".txt"), expected
            )
            metrics[engine + "_source_psnr_db"] = psnr
            metrics[engine + "_source_ssim"] = ssim
            metrics[engine + "_frames_with_pixel_differences"] = differences
    left_audio, right_audio = probe(left, "a:0"), probe(right, "a:0")
    if len(left_audio) != len(right_audio):
        raise ValueError("Output audio selections differ")
    if left_audio:
        if (
            len(left_audio) != 1
            or left_audio[0]["codec_name"] != "aac"
            or right_audio[0]["codec_name"] != "aac"
        ):
            raise ValueError("Expected one copied AAC stream")
        original_hash = audio_hash(source)
        metrics["mediana_copied_audio_matches_source"] = int(
            audio_hash(left) == original_hash
        )
        metrics["alternative_copied_audio_matches_source"] = int(
            audio_hash(right) == original_hash
        )
        metrics["source_audio_adts_sha256"] = original_hash
    return metrics
