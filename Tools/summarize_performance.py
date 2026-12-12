"""Summarize StructureStress and PerformanceAudit CSVs. Pass one or more files."""
import argparse
import csv
import math
import statistics
import sys
from collections import defaultdict
from pathlib import Path


def summarize(path, check):
    groups = defaultdict(list)
    with path.open(encoding="utf-8-sig", newline="") as source:
        reader = csv.DictReader(source)
        stress = "shapes" in reader.fieldnames
        for row in reader:
            if stress:
                # The hierarchy snapshot between phases also affects the following ProfilerRecorder sample.
                if int(row["frame"]) < 2:
                    continue
                scenario = "structures"
            else:
                scenario = row["scenario"]
                if row["phase"] == "idle":
                    scenario = "all"
                elif scenario == "track":
                    continue
            groups[scenario, row["phase"]].append(row)

    if check and stress:
        expected = {(str(run), str(i)) for run in range(1, 4) for i in range(2, 100)}
        for phase in ("warm", "idle", "burst", "settling", "rest"):
            observed = groups["structures", phase]
            if len(observed) != len(expected) or {(r["run"], r["frame"]) for r in observed} != expected:
                raise ValueError(f"{path}: incomplete stress phase {phase}")

    for (scenario, phase), rows in groups.items():
        def values(key):
            return [float(r[key]) for r in rows]

        def median(key):
            return round(statistics.median(values(key)), 3) if key in rows[0] else ""

        def mean(key):
            return round(statistics.mean(values(key)), 3)

        def p95(key):
            data = sorted(values(key))
            return round(data[math.ceil(0.95 * len(data)) - 1], 3)

        if check and stress:
            for r in rows:
                if int(r["shapes"]) != 3648 or not math.isclose(float(r["mass"]), 5.67168, abs_tol=0.0001):
                    raise ValueError(f"{path}: lost wall geometry or mass in {phase}, run {r['run']}")
                if phase in ("warm", "idle"):
                    if (r["bodies"], r["awake"], r["broken"]) != ("24", "0", "0"):
                        raise ValueError(f"{path}: unstable wall before impact")
                elif int(r["broken"]) <= 0 or int(r["bodies"]) <= 24:
                    raise ValueError(f"{path}: no fracture after impact")
        yield (path.name, scenario, phase, len(rows), median("frame_ms"), p95("frame_ms"),
               mean("physics_ms"), mean("graph_ms"), mean("split_ms"), median("gc_bytes"),
               median("gpu_ms"), median("draw_calls"), median("triangles"), median("memory_bytes"),
               median("build_ms"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("paths", nargs="+", type=Path)
    parser.add_argument("--check", action="store_true", help="Check wall integrity in a new stress run.")
    args = parser.parse_args()
    writer = csv.writer(sys.stdout, lineterminator="\n")
    writer.writerow(("file", "scenario", "phase", "frames", "median_ms", "p95_ms", "physics_mean_ms",
                     "graph_mean_ms", "split_mean_ms", "gc_median_bytes", "gpu_median_ms", "draw_median",
                     "triangles_median", "editor_median_bytes", "build_median_ms"))
    for path in args.paths:
        writer.writerows(summarize(path, args.check))
