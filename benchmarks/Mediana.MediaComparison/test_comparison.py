# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Exercise process accounting, timeouts and decoded-sample validation."""

from __future__ import annotations

import io
import json
import os
import struct
import subprocess
import sys
import tempfile
import unittest
import wave
from collections.abc import Callable
from dataclasses import asdict, replace
from fractions import Fraction
from pathlib import Path

from comparison_models import (
    MeasuredOutput,
    Measurement,
    load_workloads,
    output_fingerprint,
)
from frame_validation import compare_frames
from media_validation import VideoTimeline, compare_video_timing
from pair_validator import PairValidator
from PIL import Image, ImageCms
from prepare_video_corpus import VideoTrack, video_workload
from run_comparison import measure
from validate_outputs import compare_decoded_audio, compare_samples, validate_pair


class ProcessMeasurementTests(unittest.TestCase):
    """The timed child must not consume another process's exit or usage."""

    def test_waits_for_specific_child_and_preserves_nonzero_exit(self) -> None:
        with tempfile.TemporaryDirectory() as directory, subprocess.Popen(
            [sys.executable, "-c", "raise SystemExit(7)"]
        ) as other:
            result = measure(
                [sys.executable, "-c", "raise SystemExit(3)"],
                dict(os.environ),
                Path(directory) / "run.log",
                5,
            )
            self.assertEqual(result[3:], (3, False))
            self.assertGreater(result[2], 0)
            self.assertEqual(other.wait(), 7)

    def test_timeout_terminates_and_reaps_child(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            result = measure(
                [sys.executable, "-c", "import time; time.sleep(20)"],
                dict(os.environ),
                Path(directory) / "run.log",
                0.1,
            )
            self.assertEqual(result[3:], (-9, True))

    def test_waited_for_descendant_cpu_is_included(self) -> None:
        child = "import time\nend = time.process_time() + 0.2\nwhile time.process_time() < end:\n    pass"
        parent = (
            "import subprocess, sys\n"
            f"subprocess.run([sys.executable, '-c', {child!r}], check=True)"
        )
        with tempfile.TemporaryDirectory() as directory:
            result = measure(
                [sys.executable, "-c", parent],
                dict(os.environ),
                Path(directory) / "descendant.log",
                10,
            )
            self.assertEqual(result[3:], (0, False))
            self.assertGreaterEqual(result[1], 0.19)

    def test_parent_memory_is_excluded_from_child_peak_rss(self) -> None:
        parent_memory = bytearray(b"\x01") * (64 * 1024 * 1024)
        with tempfile.TemporaryDirectory() as directory:
            result = measure(
                [sys.executable, "-c", "raise SystemExit(0)"],
                dict(os.environ),
                Path(directory) / "memory.log",
                10,
            )
            self.assertEqual(result[3:], (0, False))
            self.assertGreater(result[2], 0)
            self.assertLess(result[2], len(parent_memory) // 2)


class SampleValidationTests(unittest.TestCase):
    """Compare decoded data rather than file-container identity."""

    def test_float_pcm_compares_finite_samples_on_the_original_grid(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            left = Path(directory) / "mediana.f32le"
            right = Path(directory) / "reference.f32le"
            left.write_bytes(struct.pack("<ff", 0.5, 0.25))
            right.write_bytes(struct.pack("<ff", 0.5, 0.0))
            result = validate_pair(left, right)
            self.assertEqual(2, result["samples"])
            self.assertEqual(1, result["different_samples"])
            self.assertEqual(0.25, result["max_absolute_error"])
            self.assertEqual(0.5, result["relative_l2"])

            right.write_bytes(struct.pack("<f", 0.5))
            with self.assertRaisesRegex(ValueError, "sample lengths differ"):
                validate_pair(left, right)

            right.write_bytes(struct.pack("<ff", 0.5, float("nan")))
            with self.assertRaisesRegex(ValueError, "samples must be finite"):
                validate_pair(left, right)

    def test_compressed_audio_quality_applies_encoder_trimming(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            reference = root / "reference.f32le"
            candidate = root / "candidate.f32le"
            samples = struct.pack("<8f", 0.1, -0.1, 0.2, -0.2, 0.3, -0.3, 0.4, -0.4)
            reference.write_bytes(samples)
            candidate.write_bytes(b"\0" * 16 + samples + b"\0" * 8)
            frames, rmse, snr, maximum = compare_decoded_audio(
                reference, candidate, 2, 2, 1
            )
            self.assertEqual(frames, 4)
            self.assertEqual(rmse, 0.0)
            self.assertTrue(snr == float("inf"))
            self.assertEqual(maximum, 0.0)

            candidate.write_bytes(b"\0" * 16 + samples[:-4] + b"\0" * 8)
            with self.assertRaisesRegex(ValueError, "frame counts differ"):
                compare_decoded_audio(reference, candidate, 2, 2, 1)

    def test_audio_hash_requires_a_complete_matching_digest(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            left = Path(directory) / "mediana.audiohash"
            right = Path(directory) / "reference.audiohash"
            digest = "a" * 64
            left.write_text(f"frames=4; samples=44100; bytes=352800; sha256={digest}\n")
            right.write_text(f"SHA256={digest}\n")
            result = validate_pair(left, right)
            self.assertEqual(44100, result["samples_per_channel"])
            self.assertEqual(352800, result["decoded_bytes"])
            self.assertEqual(digest, result["pcm_sha256"])

            right.write_text(f"SHA256={'b' * 64}\n")
            with self.assertRaisesRegex(ValueError, "Decoded audio SHA-256 differs"):
                validate_pair(left, right)

            right.write_text(f"SHA256={digest[:63]}\n")
            with self.assertRaisesRegex(ValueError, "Expected a complete audio"):
                validate_pair(left, right)

    def test_float_pcm_channel_permutation_keeps_frames_intact(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            left = Path(directory) / "mediana.f32le"
            right = Path(directory) / "reference.f32le"
            frames = 11_000
            order = (0, 2, 1, 4, 5, 3)
            left.write_bytes(struct.pack("<6f", 1, 3, 2, 5, 6, 4) * frames)
            right.write_bytes(struct.pack("<6f", 1, 2, 3, 4, 5, 6) * frames)
            compared = validate_pair(left, right, reference_pcm_order=order)
            self.assertEqual(6, compared["channels"])
            self.assertEqual(frames, compared["samples_per_channel"])
            self.assertEqual(0, compared["different_samples"])
            with self.assertRaisesRegex(ValueError, "channel permutation"):
                validate_pair(left, right, reference_pcm_order=(0, 0))
            left.write_bytes(struct.pack("<f", 1))
            right.write_bytes(struct.pack("<f", 1))
            with self.assertRaisesRegex(ValueError, "sample lengths differ or"):
                validate_pair(left, right, reference_pcm_order=order)

    def test_signed_pcm_subtraction_does_not_overflow(self) -> None:
        result = compare_samples(
            io.BytesIO(struct.pack("<hh", -32768, 32767)).read,
            io.BytesIO(struct.pack("<hh", 32767, -32768)).read,
            "<i2",
        )
        self.assertEqual(result["max_absolute_error"], 65535)
        self.assertEqual(result["different_samples"], 2)

    def test_hls_fingerprint_includes_segment_contents(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            playlist, segment = (
                Path(directory) / "index.m3u8",
                Path(directory) / "segment.ts",
            )
            playlist.write_text("#EXTM3U\nsegment.ts\n#EXT-X-ENDLIST\n")
            segment.write_bytes(b"first")
            size, digest = output_fingerprint(playlist)
            self.assertEqual(size, playlist.stat().st_size + 5)
            segment.write_bytes(b"other")
            self.assertNotEqual(output_fingerprint(playlist)[1], digest)

    def test_sample_length_mismatch_is_rejected(self) -> None:
        with self.assertRaisesRegex(ValueError, "lengths differ"):
            compare_samples(io.BytesIO(b"12").read, io.BytesIO(b"1").read, "u1")

    def test_wave_metadata_is_excluded_but_all_frames_are_compared(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            left = Path(directory) / "left.wav"
            right = Path(directory) / "right.wav"
            with wave.open(str(left), "wb") as output:
                output.setparams((1, 2, 48000, 0, "NONE", "not compressed"))
                output.writeframes(struct.pack("<hhh", -1, 0, 32767))
            original = left.read_bytes()
            tagged = bytearray(
                original[:36] + b"JUNK\x04\x00\x00\x00test" + original[36:]
            )
            struct.pack_into("<I", tagged, 4, len(tagged) - 8)
            right.write_bytes(tagged)
            result = validate_pair(left, right)
            self.assertEqual(result["max_absolute_error"], 0)
            self.assertEqual(result["frames"], 3)

    def test_image_profiles_are_normalized_before_color_comparison(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            left, right = Path(directory) / "left.png", Path(directory) / "right.png"
            image = Image.new("RGBA", (8, 8), (17, 81, 197, 93))
            serialize_profile: Callable[[], bytes] = ImageCms.ImageCmsProfile(
                ImageCms.createProfile("sRGB")
            ).tobytes
            profile = serialize_profile()
            image.save(left, icc_profile=profile)
            image.save(right)
            result = validate_pair(left, right)
            self.assertEqual(result["different_samples"], 0)
            self.assertEqual(result["samples"], 256)

    def test_frame_validation_requires_complete_streams(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            left, right = (
                Path(directory) / "left.framehash",
                Path(directory) / "right.framehash",
            )
            digest = "a" * 64
            left.write_text(f"#tb 0: 1/24\n0, 0, 0, 1, 1536, {digest}\n")
            right.write_text(f"#tb 0: 1/48\n0, 0, 0, 2, 1536, {digest}\n")
            self.assertEqual(compare_frames(left, right)["different_frame_timings"], 0)
            with right.open("a") as stream:
                stream.write(f"0, 2, 2, 2, 1536, {digest}\n")
            with self.assertRaisesRegex(ValueError, "frame counts differ"):
                compare_frames(left, right)

    def test_corpus_workload_keeps_track_index_and_source_precision(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            manifest = Path(directory) / "manifest.json"
            case = video_workload(
                Path("webm/sample with spaces.webm"),
                VideoTrack(2, "vp9", "Profile 2", "yuv420p10le", 512, 256),
                "FATE",
                2,
                "b" * 64,
            )
            manifest.write_text(json.dumps([asdict(case)]))
            self.assertEqual(load_workloads(manifest), [case])
            self.assertIn("0:2", case.alternative.arguments)
            self.assertIn("yuv420p10le", case.alternative.arguments)
            self.assertIn("-noautoscale", case.alternative.arguments)
            self.assertEqual(case.mediana.arguments[-1], "2")
            manifest.write_text(
                json.dumps([asdict(replace(case, input="nested/../outside"))])
            )
            with self.assertRaisesRegex(ValueError, "within the input directory"):
                load_workloads(manifest)

    def test_frame_validation_preserves_clock_changes(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            left = Path(directory) / "left.framehash"
            right = Path(directory) / "right.framehash"
            digest = "a" * 64
            left.write_text(
                f"#tb 0: 1/25\n0, 0, 0, 1, 1536, {digest}\n"
                f"#tb 0: 1/90000\n0, 3600, 3600, 3600, 1536, {digest}\n"
            )
            right.write_text(
                f"#tb 0: 1/25\n0, 0, 0, 1, 1536, {digest}\n"
                f"0, 1, 1, 1, 1536, {digest}\n"
            )
            self.assertEqual(compare_frames(left, right)["different_frame_timings"], 0)

    def test_frame_validation_accepts_equivalent_quantized_clocks(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            left = Path(directory) / "left.framehash"
            right = Path(directory) / "right.framehash"
            digest = "a" * 64
            left.write_text(
                "#tb 0: 1/1000000000\n"
                f"0, 0, 0, 41666666, 1536, {digest}\n"
            )
            right.write_text(
                "#tb 0: 1/24\n"
                f"0, 0, 0, 1, 1536, {digest}\n"
            )
            result = compare_frames(left, right)
            self.assertEqual(result["different_frame_timings"], 0)

    def test_strict_frame_validation_rejects_hash_and_clock_differences(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            validator = PairValidator(root, 10, require_identical_frames=True)
            products: dict[str, MeasuredOutput] = {}
            for engine, position, digest in (
                ("mediana", 1, "a" * 64),
                ("alternative", 2, "b" * 64),
            ):
                path = root / f"{engine}.framehash"
                path.write_text(
                    f"#tb 0: 1/24\n0, {position}, {position}, 1, 1536, {digest}\n"
                )
                size, checksum = output_fingerprint(path)
                products[engine] = MeasuredOutput(
                    Measurement(
                        "fixture", engine, 1, 0, 0, 0, 0, False, size, checksum
                    ),
                    path,
                )
            result = validator.compare("fixture", 1, root / "source.mp4", products)
            self.assertFalse(result["validation_succeeded"])
            self.assertEqual(result["different_frame_hashes"], 1)
            self.assertEqual(result["different_frame_timings"], 1)

    def test_strict_frame_validation_reports_missing_timing(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            validator = PairValidator(root, 10, require_identical_frames=True)
            products: dict[str, MeasuredOutput] = {}
            digest = "a" * 64
            for engine, timestamp, duration in (
                ("mediana", "N/A", "N/A"),
                ("alternative", "0", "1"),
            ):
                path = root / f"{engine}.framehash"
                path.write_text(
                    f"#tb 0: 1/24\n0, {timestamp}, {timestamp}, {duration}, 1536, {digest}\n"
                )
                size, checksum = output_fingerprint(path)
                products[engine] = MeasuredOutput(
                    Measurement(
                        "fixture", engine, 1, 0, 0, 0, 0, False, size, checksum
                    ),
                    path,
                )
            result = validator.compare("fixture", 1, root / "source.mp4", products)
            self.assertFalse(result["validation_succeeded"])
            self.assertEqual(result["frames"], 1)
            self.assertEqual(result["different_frame_hashes"], 0)
            self.assertEqual(result["different_frame_timings"], 0)
            self.assertEqual(result["frames_with_unknown_timestamp"], 1)
            self.assertEqual(result["frames_with_unknown_duration"], 1)

    def test_video_timing_normalizes_start_and_reports_exact_pts_deviation(
        self,
    ) -> None:
        source = VideoTimeline(
            1280, 720, Fraction(1, 24), (12, 13, 14), (10, 11, 12), payload_bytes=900
        )
        result = VideoTimeline(
            1280, 720, Fraction(1, 90000), (90000, 93750, 97501), (82500, 86250, 90000),
            payload_bytes=500,
        )
        self.assertEqual(
            compare_video_timing(source, result),
            {"first_pts_seconds": "1", "max_relative_pts_deviation_seconds": "1/90000"},
        )
        with self.assertRaisesRegex(
            ValueError, "strictly increasing decode timestamps"
        ):
            compare_video_timing(source, replace(result, dts=(82500, 82500, 90000)))

    def test_reuses_validation_only_for_identical_complete_outputs(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source = root / "source.rgba"
            source.write_bytes(bytes(64))
            validator = PairValidator(root, 10)
            results = []
            for repetition in range(1, 4):
                products = {}
                for engine in ("mediana", "alternative"):
                    path = root / f"{engine}.rgba"
                    content = bytearray(source.read_bytes())
                    if engine == "alternative" and repetition == 3:
                        content[-1] = 1
                    path.write_bytes(content)
                    size, digest = output_fingerprint(path)
                    products[engine] = MeasuredOutput(
                        Measurement(
                            "fixture",
                            engine,
                            repetition,
                            0,
                            0,
                            0,
                            0,
                            False,
                            size,
                            digest,
                        ),
                        path,
                    )
                results.append(
                    validator.compare("fixture", repetition, source, products)
                )
            self.assertEqual(
                [item["source_validation_repetition"] for item in results], [1, 1, 3]
            )
            self.assertEqual([item["different_samples"] for item in results], [0, 0, 1])
            self.assertEqual(
                results[1]["validation_method"],
                "identical complete output fingerprints",
            )


if __name__ == "__main__":
    unittest.main()
