#!/usr/bin/env python3
"""Run the headless UI tests from the repository root: one CI runner's share (1 or 2), or all of them at once.

Words after the runner pick tests by name: `ci_ui_tests.py all Snapshot Keyboard` runs only the methods
whose full name contains one of the words.
"""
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
    parser.add_argument("runner", choices=("1", "2", "all"))
    parser.add_argument("names", nargs="*", help="run only the test methods whose full name contains one of these")
    args = parser.parse_args()
    command = ["dotnet", "tests/Sde.App.Tests/bin/Release/net10.0/Sde.App.Tests.dll",
               "-noColor", "-preEnumerateTheories"]
    if args.runner != "all":
        command += ["-trait-", "Category=Slow"]  # CI leaves the slow tests to local runs
    methods = json.loads(subprocess.check_output([*command, "-list", "methods/json"]))
    if args.names:
        methods = [method for method in methods if any(name in method for name in args.names)]

    # Stable across runners and discovery order. Keep each theory's rows together.
    # Each process owns its Avalonia UI thread, app and scratch home.
    shards = [[], [], [], []]
    for method in methods:
        shards[zlib.crc32(method.encode()) % len(shards)].append(method)

    picked = range(4) if args.runner == "all" else ((int(args.runner) - 1) * 2, (int(args.runner) - 1) * 2 + 1)
    if args.names and not any(shards[i] for i in picked):
        raise SystemExit(f"No UI test method here contains any of: {' '.join(args.names)}")
    with ThreadPoolExecutor(max_workers=4) as pool:
        # A few named tests can leave a shard with nothing to run.
        runs = [pool.submit(run_shard, command, i, shards[i]) for i in picked if shards[i] or not args.names]
        for run in runs:
            run.result()


if __name__ == "__main__":
    main()
