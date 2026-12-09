#!/usr/bin/env python3
"""Run the pinned-font Drop import/write/readback acceptance pipeline."""
from __future__ import annotations

import argparse
import csv
import hashlib
from io import BytesIO
import json
import subprocess
import sys
from collections import Counter
from pathlib import Path
from tempfile import TemporaryDirectory
from typing import Any

from fontTools.pens.boundsPen import BoundsPen
from fontTools.ttLib import TTFont
from fontTools.ttLib import TTLibError


ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "tests" / "Sang.Fonts.Baseline" / "Sang.Fonts.Baseline.csproj"
ASSEMBLY = PROJECT.parent / "bin" / "Release" / "net11.0" / "Sang.Fonts.Baseline.dll"
LAYOUT_TABLES = ("GDEF", "GPOS", "GSUB", "kern")
CSV_FIELDS = ("font", "sha256", "status", "stage", "glyph_count", "reason")
BOUNDS_TOLERANCE = 0.6


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def open_font(path: Path) -> TTFont:
    return TTFont(str(path), checkChecksums=2, recalcBBoxes=False, recalcTimestamp=False)


def glyph_bounds(font: TTFont, glyph_name: str) -> tuple[float, float, float, float] | None:
    glyph_set = font.getGlyphSet()
    pen = BoundsPen(glyph_set)
    glyph_set[glyph_name].draw(pen)
    return pen.bounds


def compare_semantics(source: TTFont, output: TTFont) -> tuple[int, str | None]:
    source_order = source.getGlyphOrder()
    output_order = output.getGlyphOrder()
    if len(source_order) != len(output_order):
        return len(output_order), f"glyph count changed: {len(source_order)} -> {len(output_order)}"

    source_cmap = {
        codepoint: source.getGlyphID(name)
        for codepoint, name in (source.getBestCmap() or {}).items()
    }
    output_cmap = {
        codepoint: output.getGlyphID(name)
        for codepoint, name in (output.getBestCmap() or {}).items()
    }
    if source_cmap != output_cmap:
        return len(output_order), "cmap codepoint-to-GID mappings changed"

    for glyph_id, (source_name, output_name) in enumerate(zip(source_order, output_order)):
        source_advance, source_bearing = source["hmtx"][source_name]
        output_advance, output_bearing = output["hmtx"][output_name]
        if source_advance != output_advance:
            return len(output_order), f"hmtx advance changed at GID {glyph_id}"

        source_bounds = glyph_bounds(source, source_name)
        output_bounds = glyph_bounds(output, output_name)
        if (source_bounds is None) != (output_bounds is None):
            return len(output_order), f"outline emptiness changed at GID {glyph_id}"
        if source_bounds is not None and output_bounds is not None:
            if any(
                abs(source_value - output_value) > BOUNDS_TOLERANCE
                for source_value, output_value in zip(source_bounds, output_bounds)
            ):
                return len(output_order), f"outline bounds changed at GID {glyph_id}"

        if "glyf" in source:
            if source_bearing != output_bearing:
                return len(output_order), f"hmtx left side bearing changed at GID {glyph_id}"
        elif output_bounds is not None:
            output_glyph = output["glyf"][output_name]
            if output_bearing != output_glyph.xMin:
                return len(output_order), f"CFF conversion left side bearing is inconsistent at GID {glyph_id}"

    for tag in LAYOUT_TABLES:
        if (tag in source) != (tag in output):
            return len(output_order), f"{tag} table presence changed"
        if tag in source and bytes(source.reader[tag]) != bytes(output.reader[tag]):
            return len(output_order), f"{tag} table bytes changed"
    return len(output_order), None


def check_font(path: Path, expected_hash: str | None, output_path: Path) -> dict[str, Any]:
    actual_hash = sha256(path)
    row: dict[str, Any] = {
        "font": path.relative_to(ROOT).as_posix() if path.is_relative_to(ROOT) else str(path),
        "sha256": actual_hash,
        "status": "FAIL",
        "stage": "manifest",
        "glyph_count": "",
        "reason": "",
    }
    if expected_hash is not None and actual_hash != expected_hash:
        row["reason"] = f"SHA-256 differs from manifest: expected {expected_hash}"
        return row

    build = subprocess.run(
        ["dotnet", str(ASSEMBLY), "--drop-ttf", str(path), str(output_path)],
        cwd=ROOT,
        capture_output=True,
        text=True,
        check=False,
    )
    if build.returncode:
        row["stage"] = "import-write-readback"
        row["reason"] = (build.stderr or build.stdout).strip()
        return row

    row["stage"] = "fonttools"
    try:
        with open_font(path) as source, open_font(output_path) as output:
            glyph_count, error = compare_semantics(source, output)
            row["glyph_count"] = glyph_count
            if error:
                row["reason"] = error
                return row

            roundtrip = BytesIO()
            output.save(roundtrip)
            roundtrip.seek(0)
            with TTFont(
                roundtrip, checkChecksums=2, recalcBBoxes=False, recalcTimestamp=False
            ) as reloaded:
                glyph_count, error = compare_semantics(source, reloaded)
                if error:
                    row["reason"] = f"fontTools save/reload: {error}"
                    return row
    except (OSError, TTLibError, ValueError, KeyError, AssertionError) as exception:
        row["reason"] = f"{type(exception).__name__}: {exception}"
        return row

    row["status"] = "PASS"
    row["stage"] = "complete"
    return row


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    source_group = parser.add_mutually_exclusive_group()
    source_group.add_argument(
        "--manifest",
        type=Path,
        default=ROOT / "tests" / "coverage-corpus.json",
        help="font corpus and hash baseline",
    )
    source_group.add_argument(
        "--system-fonts",
        type=Path,
        help="optional local TTF/OTF diagnostics directory; not a CI baseline",
    )
    parser.add_argument(
        "--csv",
        type=Path,
        default=ROOT / "coverage-results.csv",
        help="CSV output path",
    )
    args = parser.parse_args()

    manifest_path = args.manifest or ROOT / "tests" / "coverage-corpus.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    diagnostic = args.system_fonts is not None
    if diagnostic:
        if not args.system_fonts.is_dir():
            parser.error(f"system font directory does not exist: {args.system_fonts}")
        fonts = [
            {"path": str(path), "sha256": None}
            for path in sorted(args.system_fonts.iterdir(), key=lambda item: item.name.casefold())
            if path.is_file() and path.suffix.lower() in {".ttf", ".otf"}
        ]
        if not fonts:
            parser.error(f"no TTF or OTF files found in: {args.system_fonts}")
    else:
        fonts = manifest["fonts"]
    rows: list[dict[str, Any]] = []
    tool_error = None
    try:
        dotnet = subprocess.run(
            ["dotnet", "--version"], capture_output=True, text=True, check=False
        )
        if dotnet.returncode:
            tool_error = (dotnet.stderr or dotnet.stdout).strip()
        elif dotnet.stdout.strip() != manifest["dotnetSdkVersion"]:
            tool_error = (
                f".NET SDK {manifest['dotnetSdkVersion']} required; "
                f"found {dotnet.stdout.strip()}"
            )
    except OSError as exception:
        tool_error = f"dotnet is required: {exception}"

    try:
        import fontTools
    except ImportError as exception:
        tool_error = f"fontTools is required: {exception}"
    else:
        actual_python = f"{sys.version_info.major}.{sys.version_info.minor}"
        if not tool_error and actual_python != manifest["pythonVersion"]:
            tool_error = (
                f"Python {manifest['pythonVersion']} required; found {actual_python}"
            )
        elif not tool_error and fontTools.__version__ != manifest["fontToolsVersion"]:
            tool_error = (
                f"fontTools {manifest['fontToolsVersion']} required; "
                f"found {fontTools.__version__}"
            )

    build = None
    if tool_error is None:
        build = subprocess.run(
            ["dotnet", "build", str(PROJECT), "--configuration", "Release", "--nologo"],
            cwd=ROOT,
            capture_output=True,
            text=True,
            check=False,
        )

    with TemporaryDirectory(prefix="sang-fonts-coverage-") as temporary:
        temporary_path = Path(temporary)
        for index, font in enumerate(fonts):
            path = ROOT / font["path"]
            if tool_error:
                rows.append({
                    "font": font["path"],
                    "sha256": "",
                    "status": "FAIL",
                    "stage": "toolchain",
                    "glyph_count": "",
                    "reason": tool_error,
                })
            elif build is not None and build.returncode:
                rows.append({
                    "font": font["path"],
                    "sha256": "",
                    "status": "FAIL",
                    "stage": "build",
                    "glyph_count": "",
                    "reason": (build.stderr or build.stdout).strip(),
                })
            elif not path.is_file():
                rows.append({
                    "font": font["path"],
                    "sha256": "",
                    "status": "FAIL",
                    "stage": "manifest",
                    "glyph_count": "",
                    "reason": "font file is missing",
                })
            else:
                output_path = temporary_path / f"{index}.ttf"
                rows.append(check_font(path, font["sha256"], output_path))

    args.csv.parent.mkdir(parents=True, exist_ok=True)
    with args.csv.open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, fieldnames=CSV_FIELDS)
        writer.writeheader()
        writer.writerows(rows)

    passed = sum(row["status"] == "PASS" for row in rows)
    pass_rate = passed / len(rows) * 100 if rows else 0
    print(f"Coverage: {passed}/{len(rows)} fonts ({pass_rate:.1f}%). CSV: {args.csv}")
    for row in rows:
        if row["status"] == "FAIL":
            print(f"{row['font']}: {row['stage']}: {row['reason']}", file=sys.stderr)

    failures = Counter(row["reason"] or row["stage"] for row in rows if row["status"] == "FAIL")
    for reason, count in failures.most_common():
        print(f"{count} fonts: {reason}", file=sys.stderr)

    if diagnostic:
        return 0

    minimum = float(manifest["minimumPassRatePercent"])
    minimum_count = int(manifest["minimumFontCount"])
    if len(rows) < minimum_count:
        print(
            f"Coverage corpus too small: {len(rows)} fonts; "
            f"minimum is {minimum_count}.",
            file=sys.stderr,
        )
        return 1
    return 0 if pass_rate >= minimum else 1


if __name__ == "__main__":
    raise SystemExit(main())
