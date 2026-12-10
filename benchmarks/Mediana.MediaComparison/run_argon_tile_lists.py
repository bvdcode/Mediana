# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Verify Argon tile lists with Mediana or the AOMedia example decoder on Linux."""

from __future__ import annotations

import argparse
from collections import Counter
from dataclasses import asdict, dataclass
import fcntl
import hashlib
import json
import logging
import math
import os
from pathlib import Path
import re
import resource
import shlex
import subprocess
from tempfile import TemporaryDirectory, TemporaryFile
from threading import Event, Timer
from time import perf_counter
from zipfile import ZipFile, ZipInfo

from comparison_models import file_hash
from run_argon import diagnostic, extract_input, input_members, packaged_digest

LOGGER = logging.getLogger(__name__)


@dataclass(frozen=True)
class TileListParameters:
    """External anchor-frame count and number of composed pictures."""

    anchor_frames: int
    tile_lists: int


@dataclass(frozen=True)
class TileListOutput:
    """Complete reference exit status, streamed output digest and elapsed time."""

    status: str
    exit_code: int
    output_bytes: int
    output_md5: str
    elapsed_seconds: float
    diagnostic: str | None


def read_parameters(archive: ZipFile, member: ZipInfo) -> TileListParameters:
    """Read the prescribed counts without executing the archive recipe."""
    stream = Path(member.filename)
    recipe = stream.parent.parent / "ref_cmd" / (stream.stem + ".sh")
    tool = "$LIBAV1/examples/lightfield_tile_list_decoder"
    commands = [
        shlex.split(line)
        for line in archive.read(recipe.as_posix()).decode("ascii").splitlines()
        if line.startswith(tool + " ")
    ]
    expected = [tool, "$ARGON_STREAMS_INPUT/" + stream.name, "$ARGON_STREAMS_OUTPUT/out.yuv"]
    if len(commands) != 1 or len(commands[0]) != 5 or commands[0][:3] != expected:
        raise ValueError(f"Invalid tile-list reference invocation for {member.filename}")
    anchors, lists = map(int, commands[0][3:])
    if not (1 <= anchors <= 128 and lists > 0):
        raise ValueError(f"Invalid anchor or tile-list count for {member.filename}")
    return TileListParameters(anchors, lists)


def decode_reference(
    executable: Path, source: Path, parameters: TileListParameters, timeout: float
) -> TileListOutput:
    """Hash YUV1D output through a pipe and discard the separate anchor dumps."""
    for index in range(parameters.anchor_frames):
        (source.parent / f"ref_{index}.yuv").symlink_to(os.devnull)
    digest = hashlib.md5(usedforsecurity=False)
    output_bytes = 0
    expired = Event()
    readable, writable = os.pipe()
    with os.fdopen(readable, "rb") as stream, os.fdopen(writable, "wb") as sink, TemporaryFile() as logs:
        command = [
            str(executable), source.name, f"/proc/self/fd/{sink.fileno()}",
            str(parameters.anchor_frames), str(parameters.tile_lists),
        ]
        started = perf_counter()
        with subprocess.Popen(
            command, pass_fds=(sink.fileno(),), cwd=source.parent, stdout=logs, stderr=logs
        ) as process:
            sink.close()

            def terminate() -> None:
                if process.poll() is None:
                    expired.set()
                    process.kill()

            timer = Timer(timeout, terminate)
            timer.start()
            try:
                while block := stream.read(1024 * 1024):
                    digest.update(block)
                    output_bytes += len(block)
                code = process.wait()
            finally:
                timer.cancel()
                timer.join()
        elapsed = perf_counter() - started
        status = "timeout" if expired.is_set() else ("error" if code else "complete")
        logs.seek(0)
        lines = logs.read().decode("utf-8", errors="replace").splitlines()
    detail = " ".join(lines[-2:]) if status != "complete" else None
    return TileListOutput(status, code, output_bytes, digest.hexdigest(), elapsed, detail)


def decode_mediana(
    executable: Path, source: Path, parameters: TileListParameters, timeout: float
) -> TileListOutput:
    """Check complete picture count, native output extent and YUV1D digest."""
    output = source.with_suffix(".md5")
    program = ["dotnet", str(executable)] if executable.suffix == ".dll" else [str(executable)]
    command = [*program, "video-corpus-av1-tiles-md5", str(source), str(output), str(parameters.anchor_frames)]
    started = perf_counter()
    try:
        result = subprocess.run(
            command, capture_output=True, text=True, errors="replace", cwd=source.parent,
            timeout=timeout, check=False,
        )
    except subprocess.TimeoutExpired:
        return TileListOutput("timeout", -1, 0, "", perf_counter() - started, None)
    elapsed = perf_counter() - started
    if result.returncode:
        return TileListOutput("error", result.returncode, 0, "", elapsed, diagnostic(result))
    match = re.search(r"^pictures=(\d+); eof=true; bytes=(\d+)$", result.stdout, re.MULTILINE)
    digest = output.read_text(encoding="ascii").strip() if output.is_file() else ""
    if match is None or int(match[1]) != parameters.tile_lists or not re.fullmatch(r"[a-f0-9]{32}", digest):
        return TileListOutput("error", 0, 0, "", elapsed, "Missing complete Mediana tile-list count or digest")
    return TileListOutput("complete", 0, int(match[2]), digest, elapsed, None)


def select_members(archive: ZipFile, per_group: int | None) -> list[ZipInfo]:
    """Select whole streams in stable size order within each tile-list group."""
    selected: list[ZipInfo] = []
    counts: Counter[str] = Counter()
    for member in input_members(archive):
        group = member.filename.split("/")[-3]
        if "_large_scale_tile" in group and (per_group is None or counts[group] < per_group):
            counts[group] += 1
            selected.append(member)
    return selected


def main() -> None:
    """Compare a resumable selection with the packaged native YUV1D hashes."""
    logging.basicConfig(level=logging.INFO, format="%(message)s")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, required=True)
    engines = parser.add_mutually_exclusive_group(required=True)
    engines.add_argument("--reference", type=Path)
    engines.add_argument("--mediana", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--scratch", type=Path, required=True)
    parser.add_argument("--per-group", type=int)
    parser.add_argument("--timeout", type=float, default=120)
    args = parser.parse_args()
    if args.per_group is not None and args.per_group < 1:
        parser.error("The selection count must be positive")
    if not math.isfinite(args.timeout) or args.timeout <= 0:
        parser.error("The timeout must be finite and positive")
    if args.reference is not None and not Path("/proc/self/fd").is_dir():
        parser.error("The reference runner uses Linux process file descriptors")
    resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
    if args.reference is None:
        engine = "mediana"
        executable = args.mediana.resolve(strict=True)
        decode = decode_mediana
        scope = "Mediana process and YUV1D digest"
    else:
        engine = "reference"
        executable = args.reference.resolve(strict=True)
        decode = decode_reference
        scope = "reference process and streaming output digest"
    args.scratch.mkdir(parents=True, exist_ok=True)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(args.archive) as archive, args.output.open("a+", encoding="utf-8") as stream:
        try:
            fcntl.flock(stream, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            parser.error("A tile-list run is already writing to the output checkpoint")
        selected = select_members(archive, args.per_group)
        if not selected:
            parser.error("No Argon tile-list streams match the selection")
        inputs = {
            item.filename: (read_parameters(archive, item), packaged_digest(archive, item))
            for item in selected
        }
        inventory = [
            (item.filename, item.CRC, asdict(inputs[item.filename][0]), inputs[item.filename][1])
            for item in selected
        ]
        metadata = {
            "archive": args.archive.name,
            f"{engine}_sha256": file_hash(executable),
            "selected_index_sha256": hashlib.sha256(json.dumps(inventory).encode()).hexdigest(),
            "input_count": len(selected),
            "format": "YUV1D",
            "scope": scope,
            "cpus": sorted(os.sched_getaffinity(0)),
            "timeout_seconds": args.timeout,
        }
        metadata_path = args.output.with_suffix(".metadata.json")
        completed: dict[str, bool] = {}
        if metadata_path.is_file():
            if json.loads(metadata_path.read_text(encoding="utf-8")) != metadata:
                parser.error("Resume requires the same inputs, decoder executable and limits")
            stream.seek(0)
            for line in stream:
                entry = json.loads(line)
                member_name = entry["member"]
                if member_name in completed or member_name not in inputs:
                    parser.error("The output checkpoint contains an unexpected or duplicate input")
                completed[member_name] = entry["match"]
        else:
            if stream.tell() != 0:
                parser.error("Resume requires metadata for the existing output checkpoint")
            metadata_path.write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
        LOGGER.info("%d selected streams, %d already recorded", len(selected), len(completed))
        for member in selected:
            if member.filename in completed:
                continue
            parameters, expected = inputs[member.filename]
            with TemporaryDirectory(dir=args.scratch.resolve(), prefix="argon-tile-") as temporary:
                source = Path(temporary) / "input.obu"
                fingerprint = extract_input(archive, member, source)
                decoded = decode(executable, source, parameters, args.timeout)
            match = decoded.status == "complete" and decoded.output_bytes > 0 and decoded.output_md5 == expected
            entry = {
                "member": member.filename,
                "group": member.filename.split("/")[-3],
                "input_bytes": member.file_size,
                "input_sha256": fingerprint,
                **asdict(parameters),
                "expected_yuv_md5": expected,
                "match": match,
                engine: asdict(decoded),
            }
            print(json.dumps(entry), file=stream, flush=True)
            completed[member.filename] = match
            if not match or len(completed) % 32 == 0:
                LOGGER.info("%d/%d recorded, %s matched=%s", len(completed), len(selected), member.filename, match)
        if not all(completed.values()):
            raise SystemExit(1)


if __name__ == "__main__":
    main()
