"""Aggregate raw strict scores. Separate diagnostics never affect pass/fail."""
import json
import math
from pathlib import Path
import numpy as np

here = Path(__file__).resolve().parent


def read(name):
    return json.loads((here / name).read_text(encoding="utf8"))


def group(items):
    rows = [item["report"] for item in items]
    return {
        "count": len(rows),
        "strictPasses": sum(row["passed"] for row in rows),
        "maxima": {key: max(r[key] for r in rows) for key in ("position", "direction", "path", "power")},
        "failedSources": [r["source"] for r in rows if not r["passed"]],
    }


def vector(hit):
    return np.array([hit[k] for k in "xyz"])


def containing_lenses(point):
    # Reconstruct the two spherical arrangements from their native parameter
    # definitions, independent of Core's implementation. Every positive margin
    # below is distance to all three material boundaries in local coordinates.
    results = []
    for obj, count, tilt, rotation in [(3, 10, 15, 20), (4, 6, 10, 0)]:
        beta = math.radians(tilt)
        z = np.array([0., 0., 1.])
        for k in range(count):
            phi = math.radians(rotation + k * 360 / count)
            u = np.array([math.cos(phi), math.sin(phi), 0.])
            origin = 10 * (math.sin(beta) * u + (1 - math.cos(beta)) * z)
            axis = math.cos(beta) * z - math.sin(beta) * u
            delta = point - origin
            axial = axis.dot(delta)
            radius = np.linalg.norm(delta - axis * axial)
            if radius >= 1:
                continue
            sag = 3 - math.sqrt(9 - radius * radius)
            margin = min(axial - sag, 1 - sag - axial, 1 - radius)
            if margin > 1e-7:
                results.append(dict(object=obj, instance=k + 1, interiorMarginMm=margin))
    return results


actual = read("core-paired.json")
control = read("core-rotated.json")
switched = read("core-both-rotated.json")
native = read("native-paired.json")
rotated = read("native-rotated.json")
assert len(actual) == len(native) == 20
assert len(rotated) == len(control) == len(switched) == 10
assert all(r["status"]["errors"] == 0 and r["status"]["succeeded"] for r in native + rotated)
output = {"fly": group(actual[:10]), "hex": group(actual[10:]), "flyPermuted": group(control)}
output["flyBothPermuted"] = group(switched)
differences = []
for a, b in zip(actual[:10], switched):
    assert a["report"]["source"] == b["report"]["source"]
    assert len(a["segments"]) == len(b["segments"])
    for first, second in zip(a["segments"], b["segments"]):
        def delta(key):
            return math.sqrt(sum((first[key][axis] - second[key][axis])**2 for axis in "XYZ"))
        differences.append(dict(position=delta("End"), direction=delta("OutgoingDirection"),
                                path=abs(first["CumulativeOpticalPathLength"] - second["CumulativeOpticalPathLength"]),
                                power=abs(first["Intensity"] - second["Intensity"])))
output["corePermutationMaxima"] = {k: max(row[k] for row in differences) for k in differences[0]}
swaps = []
for row, base, turn in zip(actual[:10], native[:10], rotated):
    assert row["report"]["source"] == base["source"] == turn["source"]
    if row["report"]["passed"]:
        continue
    a, b = (capture["rays"][0]["segments"] for capture in (base, turn))
    assert np.linalg.norm(vector(a[2]) - vector(b[2])) < 1e-12
    point = (vector(a[2]) + vector(a[3])) / 2
    solids = containing_lenses(point)
    assert len(solids) >= 2 and len({s["instance"] for s in solids}) == 1
    assert a[3]["index"] == 1 and b[3]["index"] > 1
    swaps.append(dict(source=base["source"], originalSegment3MidpointMm=point.tolist(),
                      solids=solids, originalSegment3Index=a[3]["index"], rotatedSegment3Index=b[3]["index"]))
output["occupancyChecks"] = swaps

# Diagnostic only. The native values are measured by independent plates of
# two thicknesses. Core preserves the higher-precision published values.
plates = read("../led/diagnostics.json")["independentPlate"]
glass = next(p for p in plates if p["wave"] == .55)
assert glass["observed"] == glass["expandedBinary32"]
ratio = glass["observed"] / glass["catalog"]
checks = []
for row, base in zip(actual[10:], native[10:]):
    assert row["report"]["source"] == base["source"]
    glass_mm, phase_power = 0., 1.
    for n, sample in zip(base["rays"][0]["segments"][1:], row["segments"]):
        if n["index"] > 1:
            glass_mm += n["pathLength"]
        power = sample["Intensity"]
        plate_prediction = power * ratio ** (glass_mm / 25)
        checks.append(dict(source=base["source"], distanceInGlassMm=glass_mm,
                           rawErrorWatts=power - n["intensity"],
                           plateDiagnosticResidualWatts=plate_prediction - n["intensity"],
                           plateAndPhaseDiagnosticResidualWatts=plate_prediction * phase_power - n["intensity"]))
        angle = math.tau * n["pathLength"] * n["index"] / .00055
        phase_power *= math.sin(angle) ** 2 + math.sin(angle + math.pi / 2) ** 2
output["powerDiagnosticMaxima"] = {k: max(abs(r[k]) for r in checks) for k in checks[0] if k.endswith("Watts")}
output["powerDiagnostics"] = checks
(here / "comparison.json").write_text(json.dumps(output, indent=2) + "\n", encoding="utf8")
print(json.dumps({k: v for k, v in output.items() if k != "powerDiagnostics"}, indent=2))
