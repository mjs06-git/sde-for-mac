#!/usr/bin/env python3
"""Run one CI runner's share of the headless UI tests from the repository root."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET
import zlib


def run_shard(command, index, methods):
    if not methods:
        raise SystemExit(f"No UI tests discovered for shard {index}")
    output = Path("TestResults", f"ui-{index}.trx").resolve()
    output.parent.mkdir(exist_ok=True)
    print(f"UI shard {index}: {len(methods)} methods", flush=True)
    filters = [arg for method in methods for arg in ("-method", method)]
    result = subprocess.run([*command, *filters, "-trx", str(output)])
    if result.returncode:
        raise SystemExit(f"UI shard {index} failed with exit code {result.returncode}")

    # A filter that matches nothing can still exit successfully. Check every method,
    # including skipped tests and theories (one method can produce many results).
    reported = {f"{node.get('className')}.{node.get('name')}"
                for node in ET.parse(output).iterfind(".//{*}TestMethod")}
    if reported != set(methods):
        raise SystemExit(f"UI shard {index} discovery/result mismatch: {sorted(reported ^ set(methods))}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runner", type=int, choices=(1, 2))
    args = parser.parse_args()
    command = ["dotnet", "tests/Sde.App.Tests/bin/Release/net10.0/Sde.App.Tests.dll",
               "-noColor", "-trait-", "Category=Slow", "-preEnumerateTheories"]
    methods = json.loads(subprocess.check_output([*command, "-list", "methods/json"]))

    # Stable across runners and discovery order. Keep each theory's rows together.
    # Each process owns its Avalonia UI thread, app and scratch home.
    shards = [[], [], [], []]
    for method in methods:
        shards[zlib.crc32(method.encode()) % len(shards)].append(method)

    start = (args.runner - 1) * 2
    with ThreadPoolExecutor(max_workers=2) as pool:
        runs = [pool.submit(run_shard, command, i, shards[i]) for i in (start, start + 1)]
        for run in runs:
            run.result()


if __name__ == "__main__":
    main()
