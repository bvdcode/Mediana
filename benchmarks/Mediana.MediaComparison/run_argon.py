# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Verify complete Argon streams without retaining decoded video."""

from __future__ import annotations

import argparse
from _thread import LockType
from concurrent.futures import ThreadPoolExecutor, as_completed
from dataclasses import asdict, dataclass
import hashlib
import json
import os
from pathlib import Path
import re
import resource
import subprocess
from tempfile import TemporaryDirectory
from threading import Lock
from zipfile import ZipFile, ZipInfo

from comparison_models import file_hash


@dataclass(frozen=True)
class Decode:
    """EOF and output evidence for one decoder process."""

    status: str
    pictures: int | None = None
    md5: str | None = None
    diagnostic: str | None = None


@dataclass(frozen=True)
class Run:
    """Common decoder commands and scratch storage for a corpus run."""

    mediana: Path
    aomdec: Path
    scratch: Path
    timeout: float
    check_reference: str

    def decode(self, command: list[str], directory: Path) -> subprocess.CompletedProcess[str]:
        return subprocess.run(
            command, capture_output=True, text=True, errors="replace", cwd=directory,
            timeout=self.timeout, check=False,
        )

    def decode_mediana(self, source: Path) -> Decode:
        output = source.with_name("mediana.md5")
        executable = ["dotnet", str(self.mediana)] if self.mediana.suffix == ".dll" else [str(self.mediana)]
        command = [*executable, "video-corpus-yuv-md5", str(source), str(output), "0", "0", "true"]
        try:
            result = self.decode(command, source.parent)
        except subprocess.TimeoutExpired:
            return Decode("timeout")
        if result.returncode:
            return Decode("error", diagnostic=diagnostic(result))
        frames = re.search(r"pictures=(\d+); eof=true", result.stdout)
        digest = output.read_text(encoding="ascii").strip() if output.is_file() else ""
        if frames is None or not re.fullmatch(r"[a-f0-9]{32}", digest):
            return Decode("error", diagnostic="Missing complete Mediana output digest")
        return Decode("complete", int(frames[1]), digest)

    def decode_reference(self, source: Path, annex_b: bool) -> Decode:
        command = [str(self.aomdec), "--threads=1", "--all-layers", "--rawvideo", "--summary", "--md5"]
        if annex_b:
            command.append("--annexb")
        try:
            result = self.decode([*command, "-o", "-", str(source)], source.parent)
        except subprocess.TimeoutExpired:
            return Decode("timeout")
        if result.returncode:
            return Decode("error", diagnostic=diagnostic(result))
        frames = re.search(r"\d+ decoded frames/(\d+) showed frames", result.stderr)
        digest = re.search(r"^([a-f0-9]{32})\s+-\s*$", result.stdout, re.MULTILINE)
        if frames is None or digest is None:
            return Decode("error", diagnostic="Missing complete aomdec output digest")
        return Decode("complete", int(frames[1]), digest[1])

    def compare(self, archive: ZipFile, archive_lock: LockType, member: ZipInfo) -> dict[str, object]:
        group = member.filename.split("/")[-3]
        annex_b = "_not_annexb" not in group
        with TemporaryDirectory(prefix="argon-", dir=self.scratch) as temporary:
            source = Path(temporary) / ("input.av1" if annex_b else "input.obu")
            with archive_lock:
                expected = packaged_digest(archive, member)
                input_digest = extract_input(archive, member, source)

            mediana = self.decode_mediana(source)
            packaged_match = expected is not None and mediana.md5 == expected
            reference = None
            if self.check_reference == "all" or not packaged_match:
                reference = self.decode_reference(source, annex_b)
            outcome = mediana.status
            if outcome == "complete":
                outcome = "different-output"
                if packaged_match:
                    outcome = "exact-argon"
                elif reference is not None and reference.md5 == mediana.md5 and reference.pictures == mediana.pictures:
                    outcome = "exact-aomdec"
            return {
                "member": member.filename,
                "group": group,
                "input_bytes": member.file_size,
                "input_sha256": input_digest,
                "framing": "annexb" if annex_b else "obu",
                "expected_yuv_md5": expected,
                "mediana": asdict(mediana),
                "aomdec": asdict(reference) if reference is not None else None,
                "outcome": outcome,
            }


def packaged_digest(archive: ZipFile, member: ZipInfo) -> str | None:
    """Read the packaged visible-sample checksum, when published."""
    name = member.filename.replace("/streams/", "/md5_ref/").removesuffix(".obu") + ".md5"
    if name not in archive.NameToInfo:
        return None
    fields = archive.read(name).decode("ascii").lower().split()
    if not fields or not re.fullmatch(r"[a-f0-9]{32}", fields[0]):
        raise ValueError(f"Invalid packaged MD5 for {member.filename}")
    return fields[0]


def extract_input(archive: ZipFile, member: ZipInfo, source: Path) -> str:
    """Extract one encoded stream and return its SHA-256."""
    digest = hashlib.sha256()
    with archive.open(member) as compressed, source.open("wb") as target:
        while chunk := compressed.read(1024 * 1024):
            digest.update(chunk)
            target.write(chunk)
    if source.stat().st_size != member.file_size:
        raise ValueError(f"Unexpected length for {member.filename}")
    return digest.hexdigest()


def diagnostic(result: subprocess.CompletedProcess[str]) -> str:
    """Keep the diagnostic while omitting the runtime stack and scratch path."""
    lines = [line.strip() for line in result.stderr.splitlines() if line.strip()]
    for prefix in ("Unhandled exception.", "Fatal", "Error"):
        for line in lines:
            if line.startswith(prefix):
                return line
    return lines[0] if lines else f"Decoder exit {result.returncode}"


def input_members(archive: ZipFile) -> list[ZipInfo]:
    """Enumerate the original encoded streams in stable size order."""
    members = [
        item for item in archive.infolist() if item.filename.endswith(".obu") and "/streams/" in item.filename
    ]
    return sorted(members, key=lambda item: (item.file_size, item.filename))


def main() -> None:
    """Record resumable corpus results by input and executable fingerprint."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, required=True)
    parser.add_argument("--mediana", type=Path, required=True)
    parser.add_argument("--aomdec", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--scratch", type=Path, required=True)
    parser.add_argument("--revision", required=True)
    parser.add_argument("--group", action="append", required=True)
    parser.add_argument("--match", default="")
    parser.add_argument("--workers", type=int, default=4)
    parser.add_argument("--timeout", type=float, default=90)
    parser.add_argument("--reference", choices=("missing-or-different", "all"), default="missing-or-different")
    args = parser.parse_args()
    if args.workers < 1 or args.timeout <= 0:
        parser.error("Workers and timeout must be positive")
    resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
    selector = re.compile(args.match)
    scratch = args.scratch.resolve()
    scratch.mkdir(parents=True, exist_ok=True)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    run = Run(args.mediana.resolve(), args.aomdec.resolve(), scratch, args.timeout, args.reference)
    with ZipFile(args.archive) as archive:
        index = input_members(archive)
        groups = {item.filename.split("/")[-3] for item in index}
        if unknown := set(args.group) - groups:
            parser.error(f"Unknown Argon groups: {', '.join(sorted(unknown))}")
        members = [
            item for item in index if item.filename.split("/")[-3] in args.group and selector.search(item.filename)
        ]
        if not members:
            parser.error("No Argon streams match the selection")
        manifest = [[item.filename, item.file_size, item.CRC] for item in members]
        metadata = {
            "archive": args.archive.name,
            "revision": args.revision,
            "groups": sorted(set(args.group)),
            "match": args.match,
            "input_count": len(members),
            "selected_index_sha256": hashlib.sha256(json.dumps(manifest).encode()).hexdigest(),
            "mediana_sha256": file_hash(run.mediana),
            "aomdec_sha256": file_hash(run.aomdec),
            "reference_mode": run.check_reference,
            "timeout_seconds": run.timeout,
        }
        meta = args.output.with_suffix(".metadata.json")
        done: set[str] = set()
        if args.output.exists():
            if not meta.is_file() or json.loads(meta.read_text(encoding="utf-8")) != metadata:
                parser.error("Resume requires the same inputs, binaries and verification settings")
            with args.output.open(encoding="utf-8") as output:
                for line in output:
                    done.add(json.loads(line)["member"])
        else:
            meta.write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
        pending = [item for item in members if item.filename not in done]
        print(f"{len(members)} selected streams; {len(done)} recorded; {len(pending)} pending", flush=True)
        archive_lock = Lock()
        with args.output.open("a", encoding="utf-8") as output, ThreadPoolExecutor(args.workers) as pool:
            futures = {pool.submit(run.compare, archive, archive_lock, item): item for item in pending}
            try:
                for i, future in enumerate(as_completed(futures), start=len(done) + 1):
                    try:
                        row = future.result()
                    except Exception as error:
                        error.add_note(futures[future].filename)
                        raise
                    print(json.dumps(row), file=output, flush=True)
                    if i % 32 == 0 or i == len(members):
                        print(f"{i}/{len(members)} streams recorded", flush=True)
            finally:
                pool.shutdown(cancel_futures=True)


if __name__ == "__main__":
    main()
