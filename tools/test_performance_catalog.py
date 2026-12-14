# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Check workload identities and the provenance of published medians."""

from __future__ import annotations

import csv
import json
import statistics
import tempfile
import unittest
from pathlib import Path

from performance_catalog import (
    Comparison,
    group_comparisons,
    load_comparisons,
    load_results,
    render_performance,
)


class PerformanceCatalogTests(unittest.TestCase):
    """Keep the public table tied to successful, repeatable individual runs."""

    root = Path(__file__).resolve().parents[1] / "docs"

    def test_implementation_status_is_specific_to_the_operation(self) -> None:
        document = "<!-- comparisons:start --><!-- comparisons:end -->"
        cases = [
            Comparison(
                "av1-decode",
                "av1-main;mp4-classic",
                "decode",
                "AV1",
                "FFmpeg",
                "ordinary",
                "",
            ),
            Comparison(
                "av1-encode", "av1-main", "encode", "AV1", "libaom", "ordinary", ""
            ),
        ]
        implementation = {
            ("av1-main", "decode"): "partial",
            ("av1-main", "encode"): "planned",
            ("mp4-classic", "read"): "complete",
        }
        table = render_performance(document, cases, {}, implementation)
        self.assertIn("| decode: AV1 | Partial |", table)
        self.assertIn("| encode: AV1 | Planned |", table)

    def test_streaming_cases_keep_their_track_in_mixed_workloads(self) -> None:
        cases = [
            Comparison(case_id, formats, operation, "Test input", reference, track, "")
            for case_id, formats, operation, reference, track in (
                ("decode", "mp4;av1", "decode", "FFmpeg", "ordinary"),
                ("encode", "mp4;av1", "encode", "FFmpeg", "heavy"),
                ("segment", "mp4;av1;hls", "process", "FFmpeg", "ordinary"),
                ("segment-large", "mp4;av1;hls", "process", "FFmpeg", "heavy"),
                ("inspect", "mp4", "read", "FFmpeg", "ordinary"),
                ("optimize", "mp4;av1;hls", "process", "Mediana baseline", "heavy"),
            )
        ]
        groups = group_comparisons(
            cases,
            {"mp4": "container", "av1": "video-codec", "hls": "streaming"},
            {"mp4": "MP4", "av1": "AV1", "hls": "HLS"},
        )
        self.assertEqual(groups["video-av1.md"], [cases[0]])
        self.assertEqual(groups["video-encoding.md"], [cases[1]])
        self.assertEqual(groups["streaming.md"], [cases[2]])
        self.assertEqual(groups["streaming-heavy.md"], [cases[3]])
        self.assertEqual(groups["containers.md"], [cases[4]])
        self.assertEqual(groups["streaming-optimizations.md"], [cases[5]])

    def test_video_decode_pages_follow_codec_families(self) -> None:
        cases = [
            Comparison(case_id, formats, operation, "Test input", "FFmpeg", "ordinary", "")
            for case_id, formats, operation in (
                ("prores-decode", "mov;prores-422;prores-4444", "decode"),
                ("prores-encode", "mov;prores-422", "encode"),
                ("mixed-decode", "av1;prores-422", "decode"),
                ("mpeg-decode", "mpeg2;mpeg4", "decode"),
                ("vp9-decode", "vp9", "decode"),
                ("avc-decode", "mov;avc-main", "decode"),
                ("avc-elementary-decode", "avc-annexb;avc-main;avc-interlaced", "decode"),
                ("avc-elementary-encode", "avc-annexb;avc-main", "encode"),
                ("av1-high-decode", "av1-high", "decode"),
                ("av1-professional-decode", "av1-professional", "decode"),
                ("av1-scalable-decode", "av1;av1-scalable", "decode"),
                ("av1-professional-encode", "av1-professional", "encode"),
            )
        ]
        names = {
            "mov": "QuickTime",
            "prores-422": "ProRes",
            "prores-4444": "ProRes",
            "av1": "AV1",
            "av1-high": "AV1",
            "av1-professional": "AV1",
            "av1-scalable": "AV1",
            "mpeg2": "MPEG-2 Video",
            "mpeg4": "MPEG-4 Visual",
            "vp9": "VP9",
            "avc-main": "H.264 / AVC",
            "avc-interlaced": "H.264 / AVC",
            "avc-annexb": "AVC",
        }
        kinds = dict.fromkeys(names, "video-codec")
        kinds["mov"] = "container"
        kinds["avc-annexb"] = "framing"
        groups = group_comparisons(cases, kinds, names)
        self.assertEqual(groups["video-intra.md"], [cases[0]])
        self.assertEqual(groups["video-encoding.md"], [cases[1], cases[7], cases[11]])
        self.assertEqual(groups["video.md"], [cases[2]])
        self.assertEqual(groups["video-mpeg.md"], [cases[3]])
        self.assertEqual(groups["video-vpx.md"], [cases[4]])
        self.assertEqual(groups["video-avc.md"], [cases[5]])
        self.assertEqual(groups["video-avc-annexb.md"], [cases[6]])
        self.assertEqual(groups["video-av1-profiles.md"], cases[8:11])

    def test_published_medians_match_individual_measurements(self) -> None:
        with (self.root / "formats/catalog.csv").open(newline="") as stream:
            identifiers = {item["id"] for item in csv.DictReader(stream)}
        cases = load_comparisons(self.root / "performance/cases.csv", identifiers)
        results = load_results(self.root / "performance/results.csv", cases)
        for result in results.values():
            raw = (
                self.root
                / "performance"
                / Path(result.report).parent
                / "measurements.jsonl"
            )
            records = [json.loads(line) for line in raw.read_text().splitlines()]
            comparisons = [
                json.loads(line)
                for line in raw.with_name("validation.jsonl").read_text().splitlines()
            ]
            checked = [row for row in comparisons if row["case"] == result.case]
            checked_repetitions = {row["repetition"] for row in checked}
            self.assertGreaterEqual(len(checked_repetitions), 3)
            self.assertEqual(len(checked), len(checked_repetitions))
            for comparison in checked:
                if comparison.get("published_scope") == "native-samples":
                    self.assertGreater(comparison["frames"], 0)
                    self.assertGreater(comparison["decoded_bytes"], 0)
                    self.assertEqual(comparison["different_frame_hashes"], 0)
                    self.assertGreater(comparison["different_frame_timings"], 0)
                else:
                    self.assertIsNot(comparison.get("validation_succeeded"), False)
                origin = comparison.get("source_validation_repetition")
                if origin is None:
                    continue
                if origin == comparison["repetition"]:
                    self.assertEqual(
                        comparison["validation_method"], "complete output comparison"
                    )
                    continue
                self.assertLess(origin, comparison["repetition"])
                source = next(row for row in checked if row["repetition"] == origin)
                self.assertEqual(
                    source["validation_method"], "complete output comparison"
                )
                for engine in ("alternative", "mediana"):
                    fingerprints = {
                        row["output_sha256"]
                        for row in records
                        if row["case"] == result.case
                        and row["engine"] == engine
                        and row["repetition"] in (origin, comparison["repetition"])
                    }
                    self.assertEqual(len(fingerprints), 1)
            for engine in ("alternative", "mediana"):
                selected = [
                    row
                    for row in records
                    if row["case"] == result.case and row["engine"] == engine
                ]
                self.assertEqual(len(selected), len(checked_repetitions))
                self.assertEqual(
                    {row["repetition"] for row in selected}, checked_repetitions
                )
                self.assertTrue(
                    all(
                        row["exit_code"] == 0 and not row["timed_out"]
                        for row in selected
                    )
                )
                for row in selected:
                    if "output_sha256" in row:
                        self.assertRegex(row["output_sha256"], r"^[0-9a-f]{64}$")
                        continue
                    comparison = next(
                        item for item in checked if item["repetition"] == row["repetition"]
                    )
                    if row.get("timed_output") == "frame-count":
                        self.assertGreater(row["frames"], 0)
                        self.assertEqual(row["frames"], comparison["frames"])
                        self.assertRegex(row["input_sha256"], r"^[0-9a-f]{64}$")
                        self.assertEqual(row["input_sha256"], comparison["input_sha256"])
                        self.assertEqual(comparison["different_frame_timings"], 0)
                        if "different_frame_hashes" in comparison:
                            self.assertEqual(comparison["different_frame_hashes"], 0)
                        else:
                            self.assertGreater(comparison["samples"], 0)
                            self.assertGreaterEqual(comparison["different_samples"], 0)
                            self.assertLessEqual(comparison["different_samples"], comparison["samples"])
                            self.assertGreaterEqual(comparison["maximum_error"], 0)
                            self.assertGreaterEqual(comparison["rmse"], 0)
                            self.assertLessEqual(comparison["rmse"], comparison["maximum_error"])
                        self.assertRegex(comparison["separate_output_sha256"][engine], r"^[0-9a-f]{64}$")
                    else:
                        self.assertRegex(row["output_md5"], r"^[0-9a-f]{32}$")
                        self.assertEqual(row["output_md5"], comparison["expected_output_md5"])
                for metric in ("elapsed_seconds", "cpu_seconds", "peak_rss_bytes"):
                    self.assertEqual(
                        float(getattr(result, f"{engine}_{metric}")),
                        statistics.median(row[metric] for row in selected),
                    )

    def test_unknown_format_reference_is_rejected(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "cases.csv"
            path.write_text(
                "id,format_ids,operation,workload,alternative,track,report\n"
                "photo,unknown,decode,Photo,Reference,ordinary,\n"
            )
            with self.assertRaisesRegex(ValueError, "Unknown comparison format"):
                load_comparisons(path, {"jpeg-baseline"})

    def test_nonfinite_measurement_is_rejected(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "report.md").touch()
            path = root / "results.csv"
            path.write_text(
                "case,alternative_elapsed_seconds,alternative_cpu_seconds,"
                "alternative_peak_rss_bytes,mediana_elapsed_seconds,"
                "mediana_cpu_seconds,mediana_peak_rss_bytes,report,quality,cpu_model\n"
                "photo,inf,1,100,1,1,100,report.md,Exact samples,Intel Core i5-12450H\n"
            )
            case = Comparison(
                "photo", "jpeg-baseline", "decode", "Photo", "Reference", "ordinary", ""
            )
            with self.assertRaisesRegex(ValueError, "Invalid measurement"):
                load_results(path, [case])


if __name__ == "__main__":
    unittest.main()
