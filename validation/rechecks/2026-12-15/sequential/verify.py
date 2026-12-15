"""Compare fresh Fourier outputs to sealed native captures. Keep the historical verdicts intact."""
import csv
import hashlib
import json
import math
import statistics
import sys
import zipfile
from bisect import bisect_left
from collections import Counter
from pathlib import Path

out = Path(__file__).resolve().parent
root = out.parents[3]
checks = out.parents[1]
study = checks / "2026-12-12/accuracy/study-95"
nov = checks / "2026-11-08"
recovery = nov / "fft-default-phase-recovery"
scratch = Path(sys.argv[1])
verified = {}


def load(path):
    return json.loads(path.read_bytes())


def digest(data):
    return hashlib.sha256(data).hexdigest()


def table(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        return {int(row["index"]): row for row in csv.DictReader(f)}


def native(record, source, points=None):
    path = checks / "2026-11-07" / record["archive"]
    if path not in verified:
        verified[path] = digest(path.read_bytes())
    assert verified[path] == record["archiveSha256"] and record["sourceSha256"] == source
    with zipfile.ZipFile(path) as z:
        data = z.read(record["dataMember"])
        assert digest(data) == record["dataSha256"]
        assert digest(z.read(record["settingsMember"])) == record["readbackSha256"]
        if points is not None and record["textSha256"]:
            text = z.read(record["dataMember"].replace("data.json", "data.txt"))
            assert digest(text) == record["textSha256"]
            entries = [line.split() for line in text.decode("utf-16").splitlines()]
            xp, yp = zip(*[(float(e[1]), float(e[2])) for e in entries if len(e) == 3 and e[0].isdigit()])
            assert all(a < b for a, b in zip(xp, xp[1:]))
            values = []
            for p in points:
                x = p["x"]
                assert xp[0] <= x <= xp[-1]
                j = bisect_left(xp, x)
                if xp[j] == x:
                    values.append(yp[j])
                else:
                    slope = (yp[j] - yp[j-1]) / (xp[j] - xp[j-1])
                    values.append(yp[j-1] + slope * (x - xp[j-1]))
            return values
        if points is not None:
            grid, = json.loads(data)["dataGrids"]
            assert grid["nx"] == grid["ny"] == 128
            for j, p in enumerate(points):
                assert grid["minX"] + grid["dx"] * (j % grid["nx"]) == p["x"]
                assert grid["minY"] + grid["dy"] * (j // grid["nx"]) == p["y"]
            return [v for row in grid["values"] for v in row]
    series, = json.loads(data)["dataSeries"]
    assert len(series["x"]) == len(series["y"]) == 300 and all(len(t) == 2 for t in series["y"])
    return series["x"], list(zip(*series["y"]))


def metric(curve, ref, policy):
    assert len(curve) == len(ref) and all(math.isfinite(v) for v in (*curve, *ref))
    diff = [abs(x - y) for x, y in zip(curve, ref)]
    scale = max(policy["absolute"], max(map(abs, ref)))
    nrmse = math.sqrt(math.fsum(d*d for d in diff) / len(diff)) / scale
    above = sum(d > policy["absolute"] + policy["relative"] * abs(y) for d, y in zip(diff, ref))
    assert nrmse <= policy["nrmse"]
    return dict(nrmse=nrmse, maxAbs=max(diff), individualValuesAboveTolerance=above)


def compare(actual, reference, policy):
    (xx, curves), (rx, refs) = actual, reference
    assert len(xx) == len(rx) == 300 and len(curves) == len(refs) == 2
    assert xx[0] == rx[0] == 0 and xx[-1] == rx[-1] == 50
    assert all(abs(x - y) <= 1e-12 for x, y in zip(xx, rx))
    assert all(a < b for a, b in zip(xx, xx[1:]))
    axes = [metric(curve, ref, policy) for curve, ref in zip(curves, refs)]
    return dict(nrmseTS=[a["nrmse"] for a in axes], maxAbs=max(a["maxAbs"] for a in axes),
                individualValuesAboveTolerance=sum(a["individualValuesAboveTolerance"] for a in axes))


def psf(mtf_result):
    previous = table(checks / "2026-12-13/seq/fft.csv")
    records = {r["index"]: r for r in load(recovery / "converged-native-comparison.json")["rows"]}
    frozen = {r["index"]: r for r in load(recovery / "frozen-low-native-comparison.json")}
    analyses = load(root / "tools/OpticalSystemDesign.ZemaxComparison/comparison-settings.json")["analyses"]
    rows = []
    for i, prior in previous.items():
        item, origin, fresh = records[i], frozen[i], load(scratch / f"{i}.json")
        assert i == fresh["index"] and item["key"] == fresh["key"] == prior["key"] == matrix[i]["key"]
        assert fresh["lens"] == origin["lens"] == matrix[i]["lens"]
        assert fresh["configuration"] == origin["configuration"] == int(matrix[i]["configuration"])
        assert origin["requestFingerprint"] == item["requestFingerprint"]
        assert origin["originalRequestFingerprint"] == mapping[i]["originalFingerprint"]
        assert matrix[i]["requestFingerprint"] == mapping[i]["effectiveFingerprint"]
        assert fresh["core"] == mtf_result["coreSha256"] and fresh["application"] == mtf_result["applicationSha256"]
        points = fresh["points"]
        assert len(points) == int(prior["samples"])
        profile = item["key"] == "FFT PSF Cross Section"
        if profile:
            assert all(a["x"] < b["x"] for a, b in zip(points, points[1:]))
        values = [p["y" if profile else "value"] for p in points]
        policy = analyses[item["key"]]["quantities"]["Irradiance"]
        assert policy["nrmse"] == float(prior["nrmseLimit"])
        low, high = [native(rec, fresh["sourceHash"], points) for rec in item["native"]]
        rows.append(dict(index=i, direct=matrix[i]["conclusion"], samples=len(values), returned=fresh["returned"],
                         nativeGrids=[n["sampling"] for n in item["native"]], nrmseLimit=policy["nrmse"],
                         nativeToNative=metric(low, high, policy), productToLow=metric(values, low, policy),
                         productToHigh=metric(values, high, policy),
                         outputSha256=digest((scratch / f"{i}.json").read_bytes())))
    assert Counter(r["direct"] for r in rows) == {"Difference": 9, "Close": 2}
    return dict(pointsPerComparison=sum(r["samples"] for r in rows), rows=rows)


def mtf():
    manifest = load(recovery / "converged-native-comparison.json")
    frozen = {r["index"]: r for r in load(recovery / "frozen-low-native-comparison.json")}
    policy_path = root / "tools/OpticalSystemDesign.ZemaxComparison/comparison-settings.json"
    assert digest(policy_path.read_bytes()) == manifest["policySha256"]
    policy = load(policy_path)["analyses"]["MTF"]["quantities"]["Modulation"]
    rows, hashes = [], set()
    for item in manifest["rows"]:
        if item["key"] != "MTF":
            continue
        i = item["index"]
        origin, fresh = frozen[i], load(scratch / f"{i}.json")
        assert i == fresh["index"] and matrix[i]["key"] == origin["key"] == "MTF"
        assert fresh["lens"] == origin["lens"] == matrix[i]["lens"]
        assert fresh["configuration"] == origin["configuration"] == int(matrix[i]["configuration"])
        assert origin["requestFingerprint"] == item["requestFingerprint"]
        assert origin["originalRequestFingerprint"] == mapping[i]["originalFingerprint"]
        assert matrix[i]["requestFingerprint"] == mapping[i]["effectiveFingerprint"]
        assert mapping[i]["explicitSurface"] == -1
        assert fresh["selectedStep"] > .5 and fresh["returned"] > 64
        hashes.add((fresh["core"], fresh["application"]))
        t, s = fresh["curves"]
        assert t["Name"] == "Field 1, T" and s["Name"] == "Field 1, S" and t["x"] == s["x"]
        current = (t["x"], [t["y"], s["y"]])
        lo, hi = item["native"]
        assert lo["sampling"] < hi["sampling"] and lo["sourceBinding"] == hi["sourceBinding"]
        low, high = [native(rec, fresh["sourceHash"]) for rec in (lo, hi)]
        rows.append(dict(index=i, selectedStep=fresh["selectedStep"], returned=fresh["returned"],
                         sourceBinding=lo["sourceBinding"], nativeGrids=[lo["sampling"], hi["sampling"]],
                         nativeToNative=compare(low, high, policy), productToLow=compare(current, low, policy),
                         productToHigh=compare(current, high, policy),
                         outputSha256=digest((scratch / f"{i}.json").read_bytes())))
    assert len(rows) == 8 and {r["index"] for r in rows} == groups["Error"]
    (core, application), = hashes
    return dict(coreSha256=core, applicationSha256=application, policy=policy, pointsPerComparison=8*2*300, rows=rows)


def historical_receipts(original, rows):
    folder = nov / "menu-frozen-differences-disposition"
    hashes = load(folder / "summary.json")["reportFileHashes"]
    for filename, expected in hashes.items():
        assert digest((folder / filename).read_bytes()) == expected
    profiles = load(folder / "profile-physical-coverage.json")
    for profile in profiles:
        assert profile["index"] in original and profile["outcome"] == "Pass" and profile["pointwisePass"]
        assert profile["workbenchPoints"] == 32 and profile["nativeReportedPoints"] == 33
        with zipfile.ZipFile(checks / profile["archive"].replace("\\", "/")) as z:
            assert digest(z.read(profile["entry"])) == profile["nativeMemberSha256"]
    receipts = {}
    for filename in {rows[i]["receipt"] for i in original}:
        data = load(folder / filename)["rows"]
        if isinstance(data, dict):
            data = list(data.values())
        receipts[filename] = {r["index"]: r for r in data}
    with zipfile.ZipFile(folder / "formal-replay.zip") as z:
        for i in original:
            row = rows[i]
            proof = receipts[row["receipt"]][i]
            assert proof["frozenVerdict"] == "Difference"
            prefix = f"formal/{i:04}/"
            execution = json.loads(z.read(prefix + "execution.json"))
            provenance = json.loads(z.read(prefix + "provenance.json"))
            assert execution["index"] == i and execution["exitCode"] == 0
            assert provenance["snapshotSha256"] == row["snapshotSha256"]
            assert provenance["requestFingerprint"] == row["requestFingerprint"]
            assert provenance["canonicalAnalysisKey"] == row["analysis"]
            assert digest(z.read(prefix + "data.json")) == row["originalWorkbenchDataSha256"]
            if "independentOutcome" in proof:
                assert proof["independentOutcome"] == "SupplementalPass"
                assert proof["capturePropertyAndSelectorReadbacksEqualToFrozen"]
                assert proof["requestFingerprint"] == row["requestFingerprint"]
            elif "numericVerdict" in proof:
                assert proof["numericVerdict"] == "Pass"
                domain = proof["comparisonDomain"]
                if domain:
                    assert proof["coverage"] == domain["coverageOfNativeSpan"] >= domain["minimumCoverage"]
                else:
                    assert proof["coverage"] == 1
                assert proof["requestFingerprint"] == row["requestFingerprint"]
            else:
                assert proof["equivalentVerdict"] == "Pass"
                assert proof["originalRequest"]["sha256"] == execution["originalRequestSha256"]
    return dict(reportFilesVerified=len(hashes), formalOutputsVerified=len(original),
                nativeExtraEndpoint=sorted(p["index"] for p in profiles),
                receiptRows={k: len(receipts[k]) for k in sorted(receipts)})


def differences():
    prev = checks / "2026-12-13/seq"
    original = groups["Difference"]
    old = table(nov / "menu-frozen-differences-disposition/by-request.csv")
    fft = table(prev / "fft.csv")
    incidence = {r["index"]: r for r in load(prev / "incidence.json")["rows"]}
    a, b, c = [original.intersection(t) for t in (old, fft, incidence)]
    assert (len(a), len(b), len(c)) == (31, 9, 1) and a | b | c == original and len(original) == 41
    for i in original:
        row = old[i] if i in a else fft[i] if i in b else incidence[i]
        assert row["lens"] == matrix[i]["lens"] and int(row["configuration"]) == int(matrix[i]["configuration"])
        if i in a:
            assert row["analysis"] == matrix[i]["key"] and row["currentIndependentAcceptance"] == "Pass"
            assert row["requestFingerprint"] == mapping[i]["originalFingerprint"]
        elif i in b:
            assert row["key"] == matrix[i]["key"] and row["allThreeNrmseWithinLimit"] == "True"
            assert max(float(row[k]) for k in ["nativeToNative", "productToLow", "productToHigh"]) <= float(row["nrmseLimit"])
        else:
            assert i == 984 and max(s["afterAbs"] for s in row["samples"]) <= 1e-6
    return dict(independentAcceptance=sorted(a), verified=historical_receipts(a, old),
                contracts=Counter(old[i]["referenceContract"] for i in a),
                convergedFft=sorted(b), incidence=sorted(c),
                incidenceMaxAbsDegrees=max(s["afterAbs"] for s in incidence[984]["samples"]))


def grid(core):
    result, expected = {}, {}
    for version in ("before", "after", "scalar"):
        folder = out if version == "before" else scratch
        lines = (folder / f"grid-{version}.jsonl").read_text(encoding="utf-8-sig").splitlines()
        rows = [json.loads(line) for line in lines]
        version_hash, = {row["hash"] for row in rows}
        if version != "before":
            assert version_hash == core
        result[version] = dict(coreSha256=version_hash)
        for waves in (1, 8):
            group = [r for r in rows if r["waves"] == waves]
            assert [r["iteration"] for r in group] == list(range(10))
            identity, = {(r["paths"], r["rays"], r["evals"]) for r in group}
            assert identity == expected.setdefault(waves, identity)
            result[version][f"waves{waves}"] = dict(rays=identity[1], evaluations=identity[2], paths=identity[0],
                medianMs=statistics.median(r["ms"] for r in group[3:]),
                medianAllocatedBytes=statistics.median(r["allocated"] for r in group[3:]))
    return result


if not __debug__:
    raise RuntimeError("Verification requires Python assertions")
matrix = table(study / "requests.csv")
mapping = {row["index"]: row for row in load(study / "request-mapping.json")}
assert len(matrix) == 3024
groups = {name: {i for i, r in matrix.items() if r["conclusion"] == name} for name in ("Error", "Difference")}
result = dict(historicalCounts=Counter(row["conclusion"] for row in matrix.values()),
              historicalDifferenceEvidence=differences(), mtf=mtf())
result["grid"] = grid(result["mtf"]["coreSha256"])
result["psf"] = psf(result["mtf"])
(scratch / "summary.json").write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
print("Verified 8 MTF and 11 PSF cases, 41 linked dispositions and 60 grid runs")
