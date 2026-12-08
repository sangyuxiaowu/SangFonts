#!/usr/bin/env python3
"""Compare Sang.Fonts semantic glyph data against fontTools."""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
from pathlib import Path
from typing import Any

from fontTools.pens.basePen import BasePen
from fontTools.pens.boundsPen import BoundsPen
from fontTools.pens.transformPen import TransformPen
from fontTools.ttLib import TTCollection, TTFont


ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "tests" / "Sang.Fonts.Baseline" / "Sang.Fonts.Baseline.csproj"
ASSEMBLY = PROJECT.parent / "bin" / "Release" / "net11.0" / "Sang.Fonts.Baseline.dll"
DEFAULT_FONTS = [
    ROOT / "tests" / "Sang.Fonts.Tests" / "Fixtures" / "latin" / "base.otf",
    ROOT / "tests" / "Sang.Fonts.Tests" / "Fixtures" / "latin" / "base.ttf",
]


class RawComponentMixin:
    def addComponent(self, glyph_name: str, transformation: tuple[float, ...]) -> None:
        glyf_table = getattr(self.glyphSet, "glyfTable", None)
        if glyf_table is None:
            super().addComponent(glyph_name, transformation)
            return
        glyf_table[glyph_name].draw(TransformPen(self, transformation), glyf_table, offset=0)


class OutlinePen(RawComponentMixin, BasePen):
    def __init__(self, glyph_set: Any) -> None:
        super().__init__(glyph_set)
        self.contours: list[dict[str, Any]] = []
        self._start: tuple[float, float] | None = None
        self._point: tuple[float, float] | None = None
        self._segments: list[dict[str, Any]] = []

    def _moveTo(self, point: tuple[float, float]) -> None:
        self._finish(False)
        self._start = self._point = point
        self._segments = []

    def _lineTo(self, point: tuple[float, float]) -> None:
        self._segments.append({"kind": "line", "values": list(point)})
        self._point = point

    def _qCurveToOne(
        self, control: tuple[float, float], point: tuple[float, float]
    ) -> None:
        self._segments.append({"kind": "quadratic", "values": [*control, *point]})
        self._point = point

    def _curveToOne(
        self,
        control1: tuple[float, float],
        control2: tuple[float, float],
        point: tuple[float, float],
    ) -> None:
        self._segments.append({"kind": "cubic", "values": [*control1, *control2, *point]})
        self._point = point

    def _closePath(self) -> None:
        self._finish(True)

    def _endPath(self) -> None:
        self._finish(False)

    def _finish(self, closed: bool) -> None:
        if self._start is None:
            return
        if closed and self._point != self._start:
            self._segments.append({"kind": "line", "values": list(self._start)})
        self.contours.append({"start": list(self._start), "segments": self._segments})
        self._start = self._point = None
        self._segments = []


class RawBoundsPen(RawComponentMixin, BoundsPen):
    pass


def close_fonts(path: Path) -> list[TTFont]:
    if path.suffix.lower() == ".ttc":
        collection = TTCollection(str(path), lazy=False)
        return collection.fonts
    return [TTFont(str(path), lazy=False)]


def compare_scalar(actual: Any, expected: Any, tolerance: float, label: str, failures: list[str]) -> None:
    if actual is None or expected is None:
        if actual != expected:
            failures.append(f"{label}: {actual!r} != {expected!r}")
    elif abs(float(actual) - float(expected)) > tolerance:
        failures.append(f"{label}: {actual!r} != {expected!r}")


def compare_nested(actual: Any, expected: Any, tolerance: float, label: str, failures: list[str]) -> None:
    if isinstance(actual, (int, float)) and isinstance(expected, (int, float)):
        compare_scalar(actual, expected, tolerance, label, failures)
    elif isinstance(actual, dict) and isinstance(expected, dict):
        if actual.keys() != expected.keys():
            failures.append(f"{label}: keys {actual.keys()} != {expected.keys()}")
            return
        for key in actual:
            compare_nested(actual[key], expected[key], tolerance, f"{label}.{key}", failures)
    elif isinstance(actual, list) and isinstance(expected, list):
        if len(actual) != len(expected):
            failures.append(f"{label}: length {len(actual)} != {len(expected)}")
            return
        for index, (left, right) in enumerate(zip(actual, expected)):
            compare_nested(left, right, tolerance, f"{label}[{index}]", failures)
    elif actual != expected:
        failures.append(f"{label}: {actual!r} != {expected!r}")


def normalize_contours(contours: list[dict[str, Any]]) -> list[dict[str, Any]]:
    normalized = []
    for source in contours:
        contour = {
            "start": list(source["start"]),
            "segments": [
                {"kind": segment["kind"], "values": list(segment["values"])}
                for segment in source["segments"]
            ],
        }
        segments = contour["segments"]

        candidates = [(tuple(contour["start"]), -1)]
        candidates.extend((tuple(segment["values"][-2:]), index) for index, segment in enumerate(segments))
        start, segment_index = min(candidates)
        if segment_index >= 0:
            contour["start"] = list(start)
            contour["segments"] = segments[segment_index + 1 :] + segments[: segment_index + 1]
        normalized.append(contour)
    return sorted(normalized, key=lambda contour: (contour["start"], json.dumps(contour, sort_keys=True)))


def expected_glyph(
    font: TTFont,
    glyph_id: int,
    order: list[str],
    codepoints_by_glyph: list[list[int]],
    glyph_set: Any,
) -> tuple[str, list[int], int, Any, list[Any]]:
    name = order[glyph_id]
    advance = font["hmtx"][name][0]
    bounds_pen = RawBoundsPen(glyph_set)
    outline_pen = OutlinePen(glyph_set)
    if "glyf" in font:
        glyf_table = font["glyf"]
        glyph = glyf_table[name]
        glyph.draw(bounds_pen, glyf_table, offset=0)
        glyph.draw(outline_pen, glyf_table, offset=0)
    else:
        glyph_set[name].draw(bounds_pen)
        glyph_set[name].draw(outline_pen)
    expected_contours = outline_pen.contours
    bounds = None if bounds_pen.bounds is None else list(bounds_pen.bounds)
    expected_contours = normalize_contours(expected_contours)
    return name, codepoints_by_glyph[glyph_id], advance, bounds, expected_contours


def compare_font(path: Path, tolerance: float) -> tuple[int, list[str]]:
    process = subprocess.Popen(
        ["dotnet", str(ASSEMBLY), str(path)],
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
        encoding="utf-8",
    )
    failures: list[str] = []
    glyph_count = 0
    face_index = -1
    expected_fonts: list[TTFont] = []
    current_font: TTFont | None = None
    current_order: list[str] = []
    current_codepoints_by_glyph: list[list[int]] = []
    current_glyph_set: Any = None
    current_glyph_id = 0
    try:
        assert process.stdout is not None
        for line in process.stdout:
            record = json.loads(line)
            if record["type"] == "face":
                face_index = record["faceIndex"]
                if not expected_fonts:
                    expected_fonts = close_fonts(path)
                if face_index >= len(expected_fonts):
                    failures.append(f"{path}: face {face_index} missing in fontTools")
                    continue
                current_font = expected_fonts[face_index]
                current_order = current_font.getGlyphOrder()
                if record["glyphCount"] != len(current_order):
                    failures.append(f"{path} face {face_index}: glyph count differs")
                if record["unitsPerEm"] != current_font["head"].unitsPerEm:
                    failures.append(f"{path} face {face_index}: unitsPerEm differs")
                current_codepoints_by_glyph = [[] for _ in current_order]
                for codepoint, name in (current_font.getBestCmap() or {}).items():
                    glyph_id = current_font.getGlyphID(name)
                    if glyph_id != 0:
                        current_codepoints_by_glyph[glyph_id].append(codepoint)
                current_glyph_set = current_font.getGlyphSet()
                current_glyph_id = 0
            elif record["type"] == "glyph":
                if current_font is None:
                    failures.append(f"{path}: glyph record precedes font face")
                    continue
                glyph_id = record["glyphId"]
                if glyph_id != current_glyph_id:
                    failures.append(f"{path} face {face_index}: glyph IDs are not sequential")
                current_glyph_id += 1
                glyph_count += 1
                if glyph_id >= len(current_order):
                    failures.append(f"{path} face {face_index}: glyph ID {glyph_id} is out of range")
                    continue
                name, codepoints, advance, bounds, contours = expected_glyph(
                    current_font, glyph_id, current_order, current_codepoints_by_glyph, current_glyph_set
                )
                if record["name"] is not None and record["name"] != name:
                    failures.append(f"{path} face {face_index} glyph {glyph_id}: name differs")
                if record["codePoints"] != codepoints:
                    failures.append(f"{path} face {face_index} glyph {glyph_id}: cmap mappings differ")
                if record["advanceWidth"] != advance:
                    failures.append(f"{path} face {face_index} glyph {glyph_id}: advance differs")
                compare_nested(record["bounds"], bounds, tolerance, f"{path} glyph {glyph_id} bbox", failures)
                normalized = normalize_contours(record["contours"])
                compare_nested(normalized, contours, tolerance, f"{path} glyph {glyph_id} outline", failures)

        stderr = process.stderr.read() if process.stderr is not None else ""
        status = process.wait()
        if status != 0:
            failures.append(f"{path}: Sang.Fonts failed ({stderr.strip() or status})")
        elif expected_fonts and face_index + 1 != len(expected_fonts):
            failures.append(f"{path}: TTC face count differs")
        if current_font is not None and current_glyph_id != len(current_order):
            failures.append(f"{path} face {face_index}: glyph count differs")
    finally:
        if process.poll() is None:
            process.kill()
            process.wait()
        for font in expected_fonts:
            font.close()
    return glyph_count, failures


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fonts", nargs="*", type=Path, help="font paths to compare")
    parser.add_argument("--system-ttf", type=Path, help="compare TTFs from this directory")
    parser.add_argument("--limit", type=int, default=120, help="maximum system TTF count (default: 120)")
    parser.add_argument("--tolerance", type=float, default=1e-3, help="coordinate tolerance (default: 1e-3)")
    args = parser.parse_args()

    if args.system_ttf:
        fonts = sorted(args.system_ttf.glob("*.ttf"), key=lambda path: path.name.casefold())[:args.limit]
    else:
        fonts = args.fonts or DEFAULT_FONTS
    if not fonts:
        parser.error("no font files were selected")

    build = subprocess.run(
        ["dotnet", "build", str(PROJECT), "--configuration", "Release", "--nologo"],
        cwd=ROOT,
        capture_output=True,
        text=True,
        check=False,
    )
    if build.returncode:
        sys.stderr.write(build.stdout + build.stderr)
        return build.returncode

    checked_fonts = checked_glyphs = passed_fonts = 0
    failures: list[str] = []
    for path in fonts:
        checked_fonts += 1
        glyphs, errors = compare_font(path.resolve(), args.tolerance)
        checked_glyphs += glyphs
        passed_fonts += not errors
        failures.extend(errors)
        print(f"{path.name}: {glyphs} glyphs, {'FAIL' if errors else 'PASS'}")

    pass_rate = passed_fonts / checked_fonts * 100
    print(
        f"Passed {passed_fonts}/{checked_fonts} fonts ({pass_rate:.1f}%); "
        f"compared {checked_glyphs} glyphs with {len(failures)} mismatches."
    )
    for failure in failures[:100]:
        print(f"  {failure}", file=sys.stderr)
    if len(failures) > 100:
        print(f"  ... {len(failures) - 100} more mismatches", file=sys.stderr)
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
