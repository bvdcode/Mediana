# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Vadim Belov <https://belov.us>

"""Build the format catalog tables from their CSV sources."""

from __future__ import annotations

import argparse
import csv
import logging
import re
from collections import Counter, defaultdict
from dataclasses import dataclass
from pathlib import Path

from performance_catalog import (
    Comparison,
    group_comparisons,
    load_comparisons,
    load_results,
    render_performance,
)

LOGGER = logging.getLogger(__name__)


CATALOG_ROOT = Path(__file__).resolve().parents[1] / "docs" / "formats"
OPERATIONS = {"read": "R", "decode": "D", "render": "V", "encode": "E", "write": "W"}
STATES = {"planned": "□", "partial": "◐", "complete": "✓"}
CHECK_FIELDS = ("implementation", "samples", "correctness", "cpu", "memory", "aot")
GROUP_PAGE_PREFIX = "coverage-"
GROUP_PAGE_MARKER = "<!-- Generated from catalog.csv, checks.csv and cases.csv. -->"


@dataclass(frozen=True)
class Format:
    """Identify one independently testable format variant."""

    id: str
    section: str
    name: str
    variant: str
    kind: str
    extensions: str
    tier: str
    specs: str
    notes: str


@dataclass(frozen=True)
class Check:
    """Track implementation and acceptance for one format operation."""

    format_id: str
    operation: str
    implementation: str
    samples: str
    correctness: str
    cpu: str
    memory: str
    aot: str
    evidence: str


def load_formats(path: Path) -> list[Format]:
    """Read format definitions without changing their order."""
    with path.open(encoding="utf-8", newline="") as stream:
        return [Format(**row) for row in csv.DictReader(stream)]


def load_checks(path: Path) -> list[Check]:
    """Read the operation checklist."""
    with path.open(encoding="utf-8", newline="") as stream:
        return [Check(**row) for row in csv.DictReader(stream)]


def validate(formats: list[Format], checks: list[Check]) -> None:
    """Reject duplicate IDs, unknown references and unsupported states."""
    identifiers = [item.id for item in formats]
    if len(identifiers) != len(set(identifiers)):
        raise ValueError("Duplicate format ID")
    pairs = [(item.format_id, item.operation) for item in checks]
    if len(pairs) != len(set(pairs)):
        raise ValueError("Duplicate format operation")
    spec_ids = set(
        re.findall(
            r'^<a id="([a-z0-9-]+)"></a>$',
            (CATALOG_ROOT / "sources.md").read_text(encoding="utf-8"),
            re.MULTILINE,
        )
    )
    for item in formats:
        if not re.fullmatch(r"[a-z0-9]+(?:-[a-z0-9]+)*", item.id):
            raise ValueError(f"Invalid format ID: {item.id}")
        if item.tier not in {"A", "B", "C"}:
            raise ValueError(f"Invalid tier: {item.id}")
        if not all((item.section, item.name, item.variant, item.kind, item.specs)):
            raise ValueError(f"Missing format field: {item.id}")
        if set(item.specs.split(";")) - spec_ids:
            raise ValueError(f"Unknown source: {item.id}")
        if not any(check.format_id == item.id for check in checks):
            raise ValueError(f"Missing operations: {item.id}")
    for check in checks:
        if check.format_id not in identifiers or check.operation not in OPERATIONS:
            raise ValueError(f"Unknown format or operation: {check}")
        for field in CHECK_FIELDS:
            if getattr(check, field) not in STATES:
                raise ValueError(f"Invalid {field}: {check}")
        has_progress = any(getattr(check, field) != "planned" for field in CHECK_FIELDS)
        if has_progress and not check.evidence:
            raise ValueError(f"Missing evidence: {check}")
        for reference in filter(None, check.evidence.split(";")):
            if not (CATALOG_ROOT / reference).is_file():
                raise ValueError(f"Missing evidence file: {reference}")


def cell(value: str) -> str:
    """Escape Markdown table delimiters."""
    return value.replace("|", "\\|").replace("\n", " ")


def section_anchor(section: str) -> str:
    """Build an anchor that is independent of section ordering."""
    return re.sub(r"[^a-z0-9]+", "-", section.lower()).strip("-")


def render_overview(
    sections: dict[str, list[Format]],
    checks: list[Check],
) -> str:
    """Render the catalog index and implementation counts."""
    implemented = [item for item in checks if item.implementation != "planned"]
    implemented_ids = {item.format_id for item in implemented}
    lines = [
        "# Format implementation catalog",
        "",
        "Mediana's target formats and independently tracked operations.",
        "",
        (
            f"**{sum(map(len, sections.values()))} variants · {len(checks)} operations · "
            f"{len(sections)} groups.**"
        ),
        "",
        (
            f"**Existing implementations: {len(implemented_ids)} variants · "
            f"{len(implemented)} operations.** "
            "These counts include implemented subsets."
        ),
        "",
        (
            "[How to use the checklist and verify completion](guide.md) · "
            "[Specifications](sources.md) ·"
        ),
        (
            "[Format definitions (CSV)](catalog.csv) · "
            "[Operation checklist (CSV)](checks.csv) · "
            "[Representative performance comparisons](../performance/README.md) · "
            "[Render.NET coverage and remaining modules](../rendering-coverage.md)"
        ),
        "",
        (
            "R = read structure/demux; D = decode; V = render; "
            "E = encode; W = write/mux/export."
        ),
        (
            "□ planned; ◐ implemented subset; ✓ complete for the stated scope. "
            "A = core; B = expansion;"
        ),
        (
            "C = specialist/legacy exploration. "
            "These tiers do not prescribe a fixed development order."
        ),
        "",
        (
            "The tables show implementation only. Samples, correctness, CPU, memory "
            "and Native AOT"
        ),
        (
            "have separate cells **for each operation** in `checks.csv`. "
            "An implementation mark"
        ),
        (
            "does not close these checks. "
            "Existing subsets remain ◐ until the row's scope is covered."
        ),
        "",
        (
            "Update the two CSV sources, then run `python3 tools/format-catalog.py` "
            "from the repository root."
        ),
        "Verify the tables with `python3 tools/format-catalog.py --check`.",
        "",
        (
            "| Group | Implemented variants | Target variants | "
            "Implemented operations | Target operations |"
        ),
        "| --- | ---: | ---: | ---: | ---: |",
    ]
    for section, formats in sections.items():
        ids = {item.id for item in formats}
        count = sum(item.format_id in ids for item in checks)
        implemented_count = sum(item.format_id in ids for item in implemented)
        implemented_variants = len(ids & implemented_ids)
        anchor = section_anchor(section)
        lines.append(
            f'| <a id="{anchor}"></a>'
            f"[{cell(section)}]({GROUP_PAGE_PREFIX}{anchor}.md) | "
            f"{implemented_variants} | {len(ids)} | {implemented_count} | {count} |"
        )
    return "\n".join(lines) + "\n"


def render_group(
    section: str,
    formats: list[Format],
    checks_by_format: dict[str, list[Check]],
    links_by_format: dict[str, list[str]],
) -> str:
    """Render one group's format variants and workload links."""
    lines = [
        f"# {section}",
        "",
        GROUP_PAGE_MARKER,
        "",
        f"[Format catalog and legend](README.md#{section_anchor(section)})",
        "",
        (
            "| ID | Format / variant | Extensions | Operations | Tier | "
            "Scope / sources | Comparisons |"
        ),
        "| --- | --- | --- | --- | :---: | --- | --- |",
    ]
    for item in formats:
        operations = " · ".join(
            f"{OPERATIONS[check.operation]} {STATES[check.implementation]}"
            for check in checks_by_format[item.id]
        )
        sources = ", ".join(
            f"[{source}](sources.md#{source})" for source in item.specs.split(";")
        )
        case_links = ", ".join(links_by_format.get(item.id, []))
        values = [
            f'<a id="{item.id}"></a>`{item.id}`',
            f"{item.name} — {item.variant}",
            item.extensions or "—",
            operations,
            item.tier,
            f"{item.notes} {sources}".strip(),
            case_links or "—",
        ]
        lines.append("| " + " | ".join(cell(value) for value in values) + " |")
    return "\n".join(lines) + "\n"


def sync_page(path: Path, updated: str, check: bool) -> None:
    """Check or write a single generated page."""
    if path.is_file() and path.read_text(encoding="utf-8") == updated:
        return
    if check:
        raise SystemExit(f"Regenerate {path.name} with python3 tools/format-catalog.py")
    path.write_text(updated, encoding="utf-8")


def sync_catalog(
    formats: list[Format],
    checks: list[Check],
    links_by_format: dict[str, list[str]],
    check: bool,
) -> None:
    """Synchronize the catalog index and one page per format group."""
    sections: dict[str, list[Format]] = defaultdict(list)
    for item in formats:
        sections[item.section].append(item)
    checks_by_format: dict[str, list[Check]] = defaultdict(list)
    for item in checks:
        checks_by_format[item.format_id].append(item)

    pages = {
        CATALOG_ROOT / f"{GROUP_PAGE_PREFIX}{section_anchor(section)}.md": render_group(
            section, section_formats, checks_by_format, links_by_format
        )
        for section, section_formats in sections.items()
    }
    if len(pages) != len(sections):
        raise ValueError("Duplicate format group page")
    group_paths = set(CATALOG_ROOT.glob(f"{GROUP_PAGE_PREFIX}*.md"))
    for obsolete in sorted(group_paths - pages.keys()):
        if GROUP_PAGE_MARKER not in obsolete.read_text(encoding="utf-8").splitlines():
            continue
        if check:
            raise SystemExit(f"Remove obsolete generated page: {obsolete.name}")
        obsolete.unlink()
    pages[CATALOG_ROOT / "README.md"] = render_overview(sections, checks)
    for page, content in pages.items():
        sync_page(page, content, check)


def comparison_links_by_format(
    groups: dict[str, list[Comparison]], page_titles: dict[str, str]
) -> dict[str, list[str]]:
    """Link each format to its workloads without repeating a benchmark page."""
    links: dict[str, list[str]] = defaultdict(list)
    for page, cases in groups.items():
        case_ids_by_format: dict[str, list[str]] = defaultdict(list)
        for case in cases:
            for identifier in case.format_ids.split(";"):
                case_ids_by_format[identifier].append(case.id)
        for identifier, case_ids in case_ids_by_format.items():
            label = case_ids[0]
            if len(case_ids) > 1:
                label = f"{page_titles[page]} ({len(case_ids)})"
            links[identifier].append(f"[{label}](../performance/{page}#{case_ids[0]})")
    return links


def main() -> None:
    """Generate the tables or check that the existing tables match."""
    logging.basicConfig(level=logging.INFO, format="%(message)s")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--check", action="store_true", help="Fail if the tables need regeneration"
    )
    args = parser.parse_args()
    formats = load_formats(CATALOG_ROOT / "catalog.csv")
    checks = load_checks(CATALOG_ROOT / "checks.csv")
    validate(formats, checks)
    performance = CATALOG_ROOT.parent / "performance"
    comparisons = load_comparisons(
        performance / "cases.csv", {item.id for item in formats}
    )
    results = load_results(performance / "results.csv", comparisons)
    implementation = {
        (item.format_id, item.operation): item.implementation for item in checks
    }
    groups = group_comparisons(
        comparisons,
        {item.id: item.kind for item in formats},
        {item.id: item.name for item in formats},
    )
    page_titles: dict[str, str] = {}
    for page, cases in groups.items():
        comparison_file = performance / page
        original = comparison_file.read_text(encoding="utf-8")
        page_titles[page] = original.partition("\n")[0].removeprefix("# ")
        updated = render_performance(original, cases, results, implementation)
        sync_page(comparison_file, updated, args.check)
    sync_catalog(formats, checks, comparison_links_by_format(groups, page_titles), args.check)
    counts = Counter(item.implementation for item in checks)
    LOGGER.info(
        "%d variants; %d operations; %s", len(formats), len(checks), dict(counts)
    )


if __name__ == "__main__":
    main()
