"""Reproduce the paired inventory at the frozen revision. Python 3.9+, Git."""

import argparse
import csv
import io
import json
from pathlib import Path
import subprocess
import sys


REVISION = "882074b526f21ad7b8515c9813047f2392313880"
HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
FIELDS = ("profile", "node_path", "use_current", "saved_id", "area", "address", "resolved_ids")


def git(*args):
    return subprocess.check_output(["git", "-C", str(ROOT), *args])


def writes(graph, current_ids=(), prefix=""):
    """IDs in a path are node IDs from successive graphs, starting at the root."""
    for node in graph["nodes"]:
        path = f"{prefix}/{node['id']}"
        kind = node["type"].removeprefix("Profile Open (v2): ")
        if kind == "Write Register":
            saved = node.get("slaveId") or 0
            use_current = bool(node.get("useCurrentSlaveId"))
            ids = current_ids if use_current else (saved,)
            if not ids:
                raise ValueError(f"{path}: current device is undefined")
            yield (path, int(use_current), saved, node.get("registerArea") or "Holding",
                   node["address"], " ".join(map(str, ids)))
        elif kind == "Subtest":
            if node.get("isEnabled") is not False and node.get("bodyGraph"):
                yield from writes(node["bodyGraph"], current_ids, path)
        elif kind in ("For Slaves", "For Slaves (repeat v1)"):
            ids = current_ids
            if not node.get("repeatOnSameSlave", kind == "For Slaves (repeat v1)"):
                if node.get("selectedSlaveIds") is not None:
                    ids = sorted(set(node["selectedSlaveIds"]))
                else:
                    ids = range(node.get("fromSlaveId", 1), node.get("toSlaveId", 20) + 1,
                                max(1, node.get("step", 1)))
                if not ids:
                    raise ValueError(f"{path}: empty device range")
            yield from writes(node["body"], ids, path)
        elif node.get("body") or node.get("bodyGraph"):
            raise ValueError(f"{path}: unsupported container {kind}")


def check_controls():
    fixed = dict(id="fixed", type="Write Register", slaveId=9, address=100)
    inherited = dict(fixed, id="inherited", slaveId=0, useCurrentSlaveId=True)
    repeat = dict(id="r", type="For Slaves (repeat v1)", body={"nodes": [inherited]})
    loop = dict(id="loop", type="For Slaves", fromSlaveId=3, toSlaveId=7, step=4,
                body={"nodes": [repeat]})
    disabled = dict(id="off", type="Subtest", isEnabled=False, bodyGraph={"nodes": [fixed]})
    actual = list(writes({"nodes": [loop, fixed, disabled]}))
    expected = [("/loop/r/inherited", 1, 0, "Holding", 100, "3 7"),
                ("/fixed", 0, 9, "Holding", 100, "9")]
    if actual != expected:
        raise ValueError(f"Failed control: {actual}")


def collect():
    files = git("ls-tree", "-z", "--name-only", f"{REVISION}:profiles").decode().split("\0")
    output = io.StringIO()
    writer = csv.writer(output, lineterminator="\n")
    writer.writerow(FIELDS)
    for name in sorted(name for name in files if name.endswith(".json")):
        profile = json.loads(git("show", f"{REVISION}:profiles/{name}"))
        rows = list(writes(profile))
        if not rows:
            raise ValueError(f"Expected write nodes in frozen profile {name}")
        writer.writerows((name, *row) for row in rows)
    return output.getvalue()


def target_sets(raw):
    by_profile = {}
    for row in csv.DictReader(io.StringIO(raw)):
        literal, contextual = by_profile.setdefault(row["profile"], (set(), set()))
        register = (row["area"], int(row["address"]))
        literal.add((int(row["saved_id"]), *register))
        for device in row["resolved_ids"].split():
            contextual.add((int(device), *register))
    return by_profile


def check_equipment_map(by_profile):
    name = "PSW+UPS-Box 8x2Pro · Параллельная проверка с SFP · 17.11.26.json"
    profile = json.loads(git("show", f"{REVISION}:profiles/{name}"))
    # Independent reading of the seven registers in the load-reset subtest.
    reset_addresses = {1412, 1413, 1414, 1415, 1420, 1421, 1430}
    expected = {(device["SlaveId"], register["Area"], register["Address"])
                for device in profile["hardware"]["Devices"] if device["Name"] == "EL-60v5"
                for register in device["Registers"]
                if register["Writable"] and register["Address"] in reset_addresses}
    literal, contextual = by_profile[name]
    if len(expected) != 56 or expected != contextual - literal:
        raise ValueError("Missing targets differ from the eight EL-60v5 equipment maps")


def summarize(by_profile):
    writer = csv.writer(sys.stdout, lineterminator="\n")
    writer.writerow(("profile", "literal", "contextual", "matched", "missed", "extra"))
    for name, (literal, contextual) in by_profile.items():
        writer.writerow((name, len(literal), len(contextual), len(literal & contextual),
                         len(contextual - literal), len(literal - contextual)))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("check", "rows", "summary"), default="check", nargs="?")
    mode = parser.parse_args().mode
    check_controls()
    if mode == "summary":
        summarize(target_sets((HERE / "rows.csv").read_text(encoding="utf-8")))
        return
    raw = collect()
    if mode == "rows":
        sys.stdout.write(raw)
        return
    if raw != (HERE / "rows.csv").read_text(encoding="utf-8"):
        raise SystemExit("Recomputed rows differ from rows.csv")
    by_profile = target_sets(raw)
    check_equipment_map(by_profile)
    summarize(by_profile)


if __name__ == "__main__":
    main()
