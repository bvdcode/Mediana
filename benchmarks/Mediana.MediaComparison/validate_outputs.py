# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Compare complete decoded samples with bounded validation scratch memory."""

from __future__ import annotations

import argparse
import io
import json
import math
import re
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
    if left.suffix in {".ts", ".m3u8"}:
        if source is None:
            raise ValueError("Original input is required for transport validation")
        return compare_media(left, right, source)
    if left.suffix in {".rgba", ".pcm", ".bin"}:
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
