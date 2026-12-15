"""Match FFT sampling before attributing differences. Read only sealed native inputs."""
import hashlib
import json
import sys
import zipfile
from pathlib import Path

import numpy as np

if not __debug__:
    raise RuntimeError("Python assertions are required")
here = Path(__file__).resolve().parent
root = here.parents[3]
checks = here.parents[1]
nov = checks / "2026-11-08"
raw = Path(sys.argv[1])
adaptive = Path(sys.argv[2])


def load(path):
    return json.loads(path.read_bytes())


def sha(data):
    return hashlib.sha256(data).hexdigest()


def checked(archive, name, expected):
    data = archive.read(name)
    assert sha(data) == expected
    return data


def product(data, picture):
    pts = data["points"]
    return (np.array([p["x"] for p in pts]), np.array([p["y"] for p in pts]) if picture else None,
            np.array([p["value" if picture else "y"] for p in pts]))


def native(data, text, picture):
    if picture:
        grid, = json.loads(data)["dataGrids"]
        assert grid["nx"] == grid["ny"] == 128
        x = np.tile(grid["minX"] + np.arange(grid["nx"]) * grid["dx"], grid["ny"])
        y = np.repeat(grid["minY"] + np.arange(grid["ny"]) * grid["dy"], grid["nx"])
        return x, y, np.array(grid["values"]).ravel()
    tokens = [line.split() for line in text.decode("utf-16").splitlines()]
    columns = np.array([(int(e[0]), float(e[1]), float(e[2])) for e in tokens if len(e) == 3 and e[0].isdigit()])
    assert np.array_equal(columns[:, 0], np.arange(len(columns))) and np.all(np.diff(columns[:, 1]) > 0)
    return columns[:, 1], None, columns[:, 2]


def project(source, domain):
    x, y, values = source
    xx, yy, _ = domain
    if yy is not None:
        assert np.array_equal(x, xx) and np.array_equal(y, yy)
        return values
    assert np.all(np.diff(x) > 0) and np.all(np.diff(xx) > 0) and xx[0] >= x[0] and xx[-1] <= x[-1]
    return np.interp(xx, x, values)


def metric(a, b, t):
    assert a.shape == b.shape and np.isfinite(a).all() and np.isfinite(b).all()
    delta = np.abs(a - b)
    return dict(count=len(a), maxAbs=float(max(delta)), above=int(np.sum(delta > t["absolute"] + t["relative"] * np.abs(b))),
                nrmse=float(np.sqrt(np.mean(delta**2)) / max(t["absolute"], max(np.abs(b)))))


def log_check():
    before, after = load(here / "log-before.json"), load(raw / "log-after.json")
    assert len(before["results"]) == len(after["results"]) == 8
    for old, new in zip(before["results"], after["results"]):
        assert all(old[k] == new[k] for k in ["wave", "axis", "normalize", "points", "linearHash"])
        assert old["minDb"] == old["maxDb"] == -120 and old["maxError"] > 110
        assert new["minDb"] < new["maxDb"] and new["maxError"] <= 1e-11
    return dict(beforeCore=before["hash"], afterCore=after["hash"],
                totalPoints=sum(row["points"] for row in after["results"]),
                maxErrorBefore=max(row["maxError"] for row in before["results"]),
                maxErrorAfter=max(row["maxError"] for row in after["results"]))


def check_controls(archive, gate):
    def rows(content):
        return {r["index"]: r for r in map(json.loads, content.decode("utf-8-sig").splitlines())}

    with zipfile.ZipFile(here / "controls-before.zip") as z:
        old = rows(z.read("cones-before.jsonl"))
    new = rows((raw / "cones-after.jsonl").read_bytes())
    assert len(old) == len(new) == 87 and old.keys() == new.keys()
    changes, limits = [], []
    total, count_before, count_after, unresolved = 0, 0, 0, 0
    for member in archive.namelist():
        if not member.endswith("fft-psf-cross-section/native/data.txt"):
            continue
        index = int(member.split("/")[2].split("-")[0])
        before, after = old[index], new[index]
        assert before["hash"] == result["decibels"]["beforeCore"]
        assert after["hash"] == result["decibels"]["afterCore"]
        readback = json.loads(archive.read(member.replace("data.txt", "captured-settings.json")))
        assert readback["properties"] == dict(SampleSize="S_32x32", Type="X_Linear", UsePolarization=False,
                                             Normalize=False, PlotScale=0, RowCol=0)
        x, _, y = native(None, archive.read(member), False)
        assert before["count"] == after["count"] == 32
        assert len(x) == len(after["x"]) == len(before["x"]) == 201
        assert (before["phase"] > .5) == (after["phase"] > .5)
        unresolved += int(after["phase"] > .5)
        total += len(x)
        for k in ("rmsT", "rmsS", "arithmeticT", "arithmeticS"):
            assert before[k] == after[k]
        b = metric(np.array(before["y"]), y, gate)
        a = metric(np.array(after["y"]), y, gate)
        count_before += b["above"]
        count_after += a["above"]
        if a["above"]:
            errors = abs(np.array(after["y"]) - y)
            affected = np.flatnonzero(errors > gate["absolute"] + gate["relative"] * abs(y))
            worst = int(np.argmax(errors))
            limits.append(dict(index=index, indicesZeroBased=affected.tolist(), worstIndex=worst,
                               worstPositionUm=after["x"][worst], maxAbs=a["maxAbs"], nrmse=a["nrmse"],
                               centerAbs=float(errors[100]), negative=int(sum(affected < 100)),
                               positive=int(sum(affected > 100))))
        dx_before = float(max(abs(np.array(before["x"]) - x)))
        dx_after = float(max(abs(np.array(after["x"]) - x)))
        assert a["above"] <= b["above"] and dx_after <= max(dx_before + 1e-10, 5.1e-6)
        if a["above"] or b["above"] or dx_before > 1e-5 or dx_after > 1e-5:
            changes.append(dict(index=index, phaseStepWaves=after["phase"],
                                coordinateErrorUm=[dx_before, dx_after], intensityAboveByIndex=[b["above"], a["above"]],
                                intensityMaxAbs=[b["maxAbs"], a["maxAbs"]]))
    assert total == 87 * 201
    # A z = -r²/2000 reflector doubles the change in angle of the normal.
    # The opposite marginal lies outside the finite Chebyshev surface.
    theta = 2 * (np.arctan(60 / 1000) - np.arctan((60 - 35.5) / 1000))
    predicted = float(15 / (2 * np.sin(theta)))
    assert abs(predicted - new[2599]["x"][-1]) <= 1e-7
    rim = {}
    for trial in map(json.loads, (raw / "rim.jsonl").read_text(encoding="utf-8-sig").splitlines()):
        i = trial["index"]
        assert trial["hash"] == result["decibels"]["afterCore"]
        member, = [m for m in archive.namelist() if f"/{i:04}-" in m and m.endswith("fft-psf-cross-section/native/data.txt")]
        _, _, ref = native(None, archive.read(member), False)
        metrics = metric(np.array(trial["y"]), ref, gate)
        series = rim.setdefault(i, dict(aspectDifference=trial["cone"], trials=[]))
        series["trials"].append(dict(xStretch=trial["sx"], yStretch=trial["sy"], nodesInside=trial["countInside"],
                                     above=metrics["above"], maxAbs=metrics["maxAbs"]))
    assert len(rim) == 4 and all(len(entry["trials"]) == 6 for entry in rim.values())
    return dict(count=len(new), points=total, phaseRejected=unresolved, intensityAboveByIndex=[count_before, count_after],
                parabolaAnalyticalUm=predicted, parabolaMeasuredUm=new[2599]["x"][-1],
                selectedRows=changes, residuals=limits, edgeControls=rim)


result = dict(decibels=log_check(), rows=[])
policy = root / "tools/OpticalSystemDesign.ZemaxComparison/comparison-settings.json"
frozen = root / "validation/repairs/2026-10-21/sequential-corpus-full-evidence.zip"
with frozen.open("rb") as f:
    archive_hash = hashlib.file_digest(f, "sha256").hexdigest()
controls = {}
for folder in ("fft-low-reference-disposition", "fft-low-close-disposition"):
    manifest = load(nov / folder / "three-way-comparison.json")
    assert manifest["policySha256"] == sha(policy.read_bytes()) and manifest["frozenArchiveSha256"] == archive_hash
    controls.update({item["index"]: item for item in manifest["rows"] if item["key"] != "MTF"})
gates = load(policy)["analyses"]
archives = {}
cores, adaptive_cores = set(), set()
with zipfile.ZipFile(frozen) as baseline:
    result["crossSections"] = check_controls(baseline, gates["FFT PSF Cross Section"]["quantities"]["Irradiance"])
    for i, item in sorted(controls.items()):
        picture = item["key"] == "PSF"
        gate = gates[item["key"]]["quantities"]["Irradiance"]
        original = 64 if picture else 32
        current = load(adaptive / f"{i}.json")
        domain = product(current, picture)
        adaptive_cores.add(current["core"])
        assert len(domain[0]) == (128 * 128 if picture else 201)
        files = {Path(p["member"]).name: checked(baseline, p["member"], p["sha256"])
                 for p in item["legacy"]["payloads"]}
        reference = native(files["data.json"], files["data.txt"], picture)
        row = dict(index=i, analysis=item["key"], policy=gate, adaptiveSampling=current["returned"], stages=[])
        refined = []
        for rec in [None, *item["native"]]:
            n = original if rec is None else rec["sampling"]
            if rec is not None:
                path = checks / "2026-11-07" / rec["archive"]
                if path not in archives:
                    archives[path] = sha(path.read_bytes())
                assert archives[path] == rec["archiveSha256"] and rec["sourceSha256"] == current["sourceHash"]
                assert rec["selectorsAndOtherPropertiesMatch"]
                with zipfile.ZipFile(path) as z:
                    checked(z, rec["settingsMember"], rec["readbackSha256"])
                    data = checked(z, rec["dataMember"], rec["dataSha256"])
                    text = None if picture else checked(z, rec["dataMember"].replace("data.json", "data.txt"), rec["textSha256"])
                    reference = native(data, text, picture)
            run = load(raw / f"{i}-{n}.json")
            cores.add(run["hash"])
            assert run["sourceHash"] == current["sourceHash"] and run["configuration"] == current["configuration"]
            assert run["index"] == i and run["n"] == n and run["wave"] > 0
            assert run["resolved"] == (rec is not None) == (run["phase"] <= .5)
            output = product(run, picture)
            assert output[0].shape == reference[0].shape
            if picture:
                project(reference, output)
            stage = dict(sampling=n, phaseStepWaves=run["phase"], phaseResolved=run["resolved"],
                         sampleSpacingUm=run["spacing"], unaberratedPeakRatio=run["peak"],
                         maxCoordinateDeltaUm=float(max(abs(output[0] - reference[0]))),
                         sameIndexOnly=metric(output[2], reference[2], gate))
            assert stage["sameIndexOnly"]["above"] == 0
            if rec is not None:
                ref = project(reference, domain)
                at_domain = project(output, domain)
                refined.append(ref)
                stage["matchedAtOriginalPositions"] = metric(at_domain, ref, gate)
                stage["adaptiveAtOriginalPositions"] = metric(domain[2], ref, gate)
                assert stage["matchedAtOriginalPositions"]["above"] == 0
                assert stage["adaptiveAtOriginalPositions"]["nrmse"] <= gate["nrmse"]
            row["stages"].append(stage)
        low, high = refined
        # Each reference defines a different tolerance interval. Disjoint intervals
        # cannot both contain the same scalar result, irrespective of the algorithm.
        radius = 2 * gate["absolute"] + gate["relative"] * (abs(low) + abs(high))
        row["disjointIntervals"] = int(np.sum(abs(low - high) > radius))
        row["nativeToNative"] = metric(low, high, gate)
        assert row["nativeToNative"]["nrmse"] <= gate["nrmse"]
        result["rows"].append(row)

assert len(controls) == 11 and len(cores) == len(adaptive_cores) == 1
result["matchedCore"], = cores
result["adaptiveCore"], = adaptive_cores
assert result["matchedCore"] == result["adaptiveCore"] == result["decibels"]["afterCore"]
result["summary"] = dict(
    perTier=sum(r["nativeToNative"]["count"] for r in result["rows"]),
    disjoint=sum(r["disjointIntervals"] for r in result["rows"]),
    adaptiveAboveHigh=sum(r["stages"][2]["adaptiveAtOriginalPositions"]["above"] for r in result["rows"]),
    sameSamplingAbove=sum(s["matchedAtOriginalPositions"]["above"] for r in result["rows"] for s in r["stages"][1:]),
    originalUnresolvedAboveByIndex=sum(r["stages"][0]["sameIndexOnly"]["above"] for r in result["rows"]))
(raw / "summary.json").write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
print(result["summary"], result["decibels"])
