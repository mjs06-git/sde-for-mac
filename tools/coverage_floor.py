#!/usr/bin/env python3
"""Fails when line coverage is below a floor. Used by CI after the tests.

Usage: coverage_floor.py RESULTS_FOLDER PERCENT

Reads every coverage.cobertura.xml under RESULTS_FOLDER (one per test project). Several test projects cover the same
code (Sde.Core is covered by most of them), so lines are merged by file and line number first: a line counts as covered
when any project covered it. Sde.TestSupport, the shared test helpers, is left out.
"""
import glob
import os
import sys
import xml.etree.ElementTree as ET


def merged_lines(folder):
    covered = {}
    for path in glob.glob(os.path.join(folder, "**", "coverage.cobertura.xml"), recursive=True):
        root = ET.parse(path).getroot()
        source = root.findtext("sources/source") or ""
        for package in root.iter("package"):
            if package.get("name") == "Sde.TestSupport":
                continue
            for cls in package.iter("class"):
                name = os.path.normpath(os.path.join(source, cls.get("filename")))
                for line in cls.find("lines"):
                    key = (name, line.get("number"))
                    covered[key] = covered.get(key, False) or int(line.get("hits")) > 0
    return covered


def main():
    folder, floor = sys.argv[1], float(sys.argv[2])
    lines = merged_lines(folder)
    if not lines:
        sys.exit(f"No coverage reports under {folder}.")
    percent = 100 * sum(lines.values()) / len(lines)
    print(f"Line coverage: {sum(lines.values())} of {len(lines)} lines, {percent:.2f}% (floor {floor}%)")
    if percent < floor:
        sys.exit(f"Line coverage {percent:.2f}% is below the floor of {floor}%.")


if __name__ == "__main__":
    main()
