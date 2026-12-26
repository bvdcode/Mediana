# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Compare complete decoded samples with bounded validation scratch memory."""

from __future__ import annotations

import argparse
import io
import json
import math
import re
import subprocess
import tempfile
import wave
from collections.abc import Callable
from pathlib import Path

import numpy as np
from comparison_models import validate_pcm_order
from frame_validation import compare_frames
from media_validation import compare_media
from PIL import Image, ImageCms


def normalized_image(image: Image.Image) -> Image.Image:
    """Compare declared ICC colors in sRGB, preserving straight alpha."""
    profile = image.info.get("icc_profile")
    if profile is not None:
        converted = ImageCms.profileToProfile(
            image.convert("RGBA"),
            ImageCms.ImageCmsProfile(io.BytesIO(profile)),
            ImageCms.createProfile("sRGB"),
            outputMode="RGBA",
        )
        if not isinstance(converted, Image.Image):
            raise TypeError("Color conversion did not return an image")
        return converted
    return image.convert("RGBA")


def compare_samples(
    read_left: Callable[[int], bytes], read_right: Callable[[int], bytes], dtype: str
) -> dict[str, int | float]:
    """Report exact agreement and error without loading complete decoded files."""
    count = different = maximum = squares = 0
    while True:
        first = read_left(262144)
        second = read_right(262144)
        if len(first) != len(second):
            raise ValueError("Decoded sample lengths differ")
        if not first:
            break
        difference = np.frombuffer(first, dtype=dtype).astype(np.int32)
        difference -= np.frombuffer(second, dtype=dtype)
        count += difference.size
        different += int(np.count_nonzero(difference))
        maximum = max(maximum, int(np.max(np.abs(difference))))
        squares += int(np.sum(difference.astype(np.int64) ** 2))
    if count == 0:
        raise ValueError("Decoded output is empty")
    return {
        "samples": count,
        "different_samples": different,
        "max_absolute_error": maximum,
        "rmse": math.sqrt(squares / count),
    }


def compare_audio_hashes(left: Path, right: Path) -> dict[str, int | str]:
    """Verify the complete native PCM stream using the same SHA-256 digest."""
    mediana = re.fullmatch(
        r"frames=([1-9][0-9]*); samples=([1-9][0-9]*); bytes=([1-9][0-9]*); sha256=([0-9a-f]{64})",
        left.read_text(encoding="ascii").strip(),
    )
    reference = re.fullmatch(
        r"SHA256=([0-9a-f]{64})", right.read_text(encoding="ascii").strip()
    )
    if mediana is None or reference is None:
        raise ValueError("Expected a complete audio SHA-256 record for each decoder")
    if mediana[4] != reference[1]:
        raise ValueError("Decoded audio SHA-256 differs")
    return {
        "representation": "native PCM SHA-256",
        "samples_per_channel": int(mediana[2]),
        "decoded_bytes": int(mediana[3]),
        "pcm_sha256": mediana[4],
    }


def compare_float_pcm(
    left: Path, right: Path, reference_pcm_order: tuple[int, ...] = ()
) -> dict[str, int | float | str]:
    """Verify finite Float32 samples and accumulate error on the original grid."""
    validate_pcm_order(reference_pcm_order)
    channels = len(reference_pcm_order)
    frame_bytes = max(1, channels) * 4
    chunk_bytes = max(1, 262144 // frame_bytes) * frame_bytes
    count = different = 0
    maximum = reference_peak = error_energy = reference_energy = 0.0
    with left.open("rb") as first, right.open("rb") as second:
        while True:
            actual = first.read(chunk_bytes)
            expected = second.read(chunk_bytes)
            if len(actual) != len(expected) or len(actual) % frame_bytes:
                raise ValueError(
                    "Decoded Float32 sample lengths differ or are incomplete"
                )
            if not actual:
                break
            sample = np.frombuffer(actual, dtype="<f4").astype(np.float64)
            reference = np.frombuffer(expected, dtype="<f4").astype(np.float64)
            if reference_pcm_order:
                reference = reference.reshape((-1, channels))[
                    :, reference_pcm_order
                ].ravel()
            if not np.isfinite(sample).all() or not np.isfinite(reference).all():
                raise ValueError("Float32 audio samples must be finite")
            difference = sample - reference
            count += sample.size
            different += int(np.count_nonzero(difference))
            maximum = max(maximum, float(np.max(np.abs(difference))))
            reference_peak = max(reference_peak, float(np.max(np.abs(reference))))
            error_energy += float(np.sum(difference * difference))
            reference_energy += float(np.sum(reference * reference))
    if count == 0:
        raise ValueError("Decoded output is empty")
    if reference_energy == 0.0 and error_energy != 0.0:
        raise ValueError("Nonzero samples differ from a silent PCM reference")
    metrics: dict[str, int | float | str] = {
        "representation": "interleaved Float32 little-endian PCM",
        "samples": count,
        "different_samples": different,
        "max_absolute_error": maximum,
        "reference_peak": reference_peak,
        "rmse": math.sqrt(error_energy / count),
        "relative_l2": (
            math.sqrt(error_energy / reference_energy) if reference_energy else 0.0
        ),
    }
    if channels:
        metrics["channels"] = channels
        metrics["samples_per_channel"] = count // channels
    return metrics


def decode_audio(path: Path, destination: Path) -> tuple[int, int, int, int, int]:
    """Decode one audio stream to Float32 PCM outside the timed operation."""
    probe = subprocess.run(
        [
            "ffprobe",
            "-v",
            "error",
            "-select_streams",
            "a:0",
            "-show_entries",
            "stream=sample_rate,channels:format_tags=iTunSMPB",
            "-of",
            "json",
            str(path),
        ],
        check=True,
        capture_output=True,
        text=True,
    )
    streams = json.loads(probe.stdout).get("streams", [])
    if len(streams) != 1:
        raise ValueError(f"Expected one audio stream in {path}")
    sample_rate = int(streams[0]["sample_rate"])
    channels = int(streams[0]["channels"])
    tags = json.loads(probe.stdout).get("format", {}).get("tags", {})
    trim_start = trim_end = 0
    if isinstance(tags, dict) and isinstance(tags.get("iTunSMPB"), str):
        values = tags["iTunSMPB"].split()
        if len(values) >= 3:
            trim_start = int(values[1], 16)
            trim_end = int(values[2], 16)
    subprocess.run(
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
            "-vn",
            "-c:a",
            "pcm_f32le",
            "-f",
            "f32le",
            str(destination),
        ],
        check=True,
        capture_output=True,
    )
    frame_bytes = channels * 4
    size = destination.stat().st_size
    if size == 0 or size % frame_bytes:
        raise ValueError(f"Decoded audio is empty or incomplete in {path}")
    return sample_rate, channels, size // frame_bytes, trim_start, trim_end


def compare_decoded_audio(
    reference: Path, candidate: Path, channels: int, trim_start: int, trim_end: int
) -> tuple[int, float, float, float]:
    """Compare a candidate against the source without retaining decoded samples."""
    frame_bytes = channels * 4
    chunk_frames = max(1, 262144 // frame_bytes)
    count = 0
    error_energy = 0.0
    reference_energy = 0.0
    maximum = 0.0
    with reference.open("rb") as first, candidate.open("rb") as second:
        candidate_start = trim_start * frame_bytes
        candidate_end = max(candidate_start, candidate.stat().st_size - trim_end * frame_bytes)
        second.seek(candidate_start)
        remaining = candidate_end - candidate_start
        expected_bytes = reference.stat().st_size
        if expected_bytes != remaining:
            raise ValueError(
                "Decoded audio frame counts differ after encoder delay trimming"
            )
        while True:
            expected = first.read(chunk_frames * frame_bytes)
            actual = second.read(min(chunk_frames * frame_bytes, max(0, remaining)))
            remaining -= len(actual)
            if not expected or not actual:
                break
            frames = min(len(expected), len(actual)) // frame_bytes
            if frames == 0:
                break
            expected_values = np.frombuffer(
                expected[: frames * frame_bytes], dtype="<f4"
            ).astype(np.float64)
            actual_values = np.frombuffer(
                actual[: frames * frame_bytes], dtype="<f4"
            ).astype(np.float64)
            if not np.isfinite(expected_values).all() or not np.isfinite(actual_values).all():
                raise ValueError("Decoded audio samples must be finite")
            difference = actual_values - expected_values
            count += difference.size
            maximum = max(maximum, float(np.max(np.abs(difference))))
            error_energy += float(np.sum(difference * difference))
            reference_energy += float(np.sum(expected_values * expected_values))
    if count == 0:
        raise ValueError("Decoded audio comparison is empty")
    rmse = math.sqrt(error_energy / count)
    snr = math.inf if error_energy == 0.0 else 10.0 * math.log10(reference_energy / error_energy)
    return count // channels, rmse, snr, maximum


def compare_encoded_audio(
    left: Path, right: Path, source: Path | None
) -> dict[str, int | float | str]:
    """Compare compressed audio by decoding both outputs against the source."""
    if source is None:
        raise ValueError("Original input is required for compressed audio validation")
    with tempfile.TemporaryDirectory() as directory:
        root = Path(directory)
        source_pcm, left_pcm, right_pcm = (
            root / "source.f32le",
            root / "left.f32le",
            root / "right.f32le",
        )
        source_rate, source_channels, source_frames, _, _ = decode_audio(source, source_pcm)
        left_rate, left_channels, left_frames, left_start, left_end = decode_audio(left, left_pcm)
        right_rate, right_channels, right_frames, right_start, right_end = decode_audio(right, right_pcm)
        if (left_rate, left_channels) != (source_rate, source_channels) or (
            right_rate,
            right_channels,
        ) != (source_rate, source_channels):
            raise ValueError("Decoded audio formats differ from the source")
        left_count, left_rmse, left_snr, left_maximum = compare_decoded_audio(
            source_pcm, left_pcm, source_channels, left_start, left_end
        )
        right_count, right_rmse, right_snr, right_maximum = compare_decoded_audio(
            source_pcm, right_pcm, source_channels, right_start, right_end
        )
    return {
        "representation": "decoded Float32 PCM against source",
        "sample_rate": source_rate,
        "channels": source_channels,
        "source_frames": source_frames,
        "mediana_frames": left_frames,
        "alternative_frames": right_frames,
        "mediana_quality_frames": left_count,
        "alternative_quality_frames": right_count,
        "mediana_source_rmse": left_rmse,
        "alternative_source_rmse": right_rmse,
        "mediana_source_snr_db": left_snr,
        "alternative_source_snr_db": right_snr,
        "mediana_source_max_absolute_error": left_maximum,
        "alternative_source_max_absolute_error": right_maximum,
        "validation_succeeded": True,
    }


def validate_pair(
    left: Path,
    right: Path,
    source: Path | None = None,
    reference_pcm_order: tuple[int, ...] = (),
) -> dict[str, int | float | str]:
    """Compare raw RGBA bytes or PCM16 WAVE data, excluding container metadata."""
    if reference_pcm_order and left.suffix != ".f32le":
        raise ValueError("Reference PCM order requires Float32 output")
    if left.suffix in {".png", ".webp", ".ppm", ".pgm"}:
        with Image.open(left) as first_image, Image.open(right) as second_image:
            if first_image.size != second_image.size:
                raise ValueError(
                    f"Image dimensions differ: {first_image.size} vs {second_image.size}"
                )
            first_rgba = normalized_image(first_image)
            second_rgba = normalized_image(second_image)
            count = different = maximum = squares = 0
            for top in range(0, first_rgba.height, 64):
                box = (0, top, first_rgba.width, min(top + 64, first_rgba.height))
                difference = np.asarray(first_rgba.crop(box)).astype(np.int16)
                difference -= np.asarray(second_rgba.crop(box))
                count += difference.size
                different += int(np.count_nonzero(difference))
                maximum = max(maximum, int(np.max(np.abs(difference))))
                squares += int(np.sum(difference.astype(np.int64) ** 2))
            metrics: dict[str, int | float | str] = {
                "representation": "decoded sRGB RGBA8; declared ICC normalized",
                "width": first_rgba.width,
                "height": first_rgba.height,
                "samples": count,
                "different_samples": different,
                "max_absolute_error": maximum,
                "rmse": math.sqrt(squares / count),
            }
            if left.suffix == ".webp" and source is not None:
                metrics["mediana_source_rmse"] = validate_pair(source, left)["rmse"]
                metrics["alternative_source_rmse"] = validate_pair(source, right)[
                    "rmse"
                ]
            return metrics
    if left.suffix == ".framehash":
        return {**compare_frames(left, right)}
    if left.suffix == ".audiohash":
        return compare_audio_hashes(left, right)
    if left.suffix == ".f32le":
        return compare_float_pcm(left, right, reference_pcm_order)
    if left.suffix in {".mp3", ".aac"}:
        return compare_encoded_audio(left, right, source)
    if left.suffix in {".ts", ".m3u8", ".mp4", ".webm", ".mkv"}:
        if source is None:
            raise ValueError("Original input is required for transport validation")
        return compare_media(left, right, source)
    if left.suffix in {".rgba", ".pcm", ".bin", ".yuv"}:
        with left.open("rb") as first, right.open("rb") as second:
            return {
                "representation": "PCM16LE" if left.suffix == ".pcm" else "raw bytes",
                **compare_samples(
                    first.read, second.read, "<i2" if left.suffix == ".pcm" else "u1"
                ),
            }
    if left.suffix == ".wav":
        with wave.open(str(left), "rb") as first, wave.open(str(right), "rb") as second:
            first_format = first.getparams()[:4]
            if first_format != second.getparams()[:4] or first.getsampwidth() != 2:
                raise ValueError(
                    "Expected matching PCM16 WAVE formats and sample counts"
                )
            return {
                "representation": "PCM16LE",
                "channels": first.getnchannels(),
                "sample_rate": first.getframerate(),
                "frames": first.getnframes(),
                **compare_samples(first.readframes, second.readframes, "<i2"),
            }
    raise ValueError(f"No sample validator for {left.suffix}")


def main() -> None:
    """Validate in a separate process so numerical imports do not affect measured RSS."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("left", type=Path)
    parser.add_argument("right", type=Path)
    parser.add_argument("--source", type=Path)
    parser.add_argument("--reference-pcm-order", nargs="+", type=int, default=())
    args = parser.parse_args()
    print(
        json.dumps(
            validate_pair(
                args.left, args.right, args.source, tuple(args.reference_pcm_order)
            )
        )
    )


if __name__ == "__main__":
    main()
