"""Publish integrity receipts after the formal runtime recheck has completed."""
import hashlib
import json
import re
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parent
GALLERY = ROOT.parent / "all-output-visual-comparison"


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def main():
    audit = read(ROOT / "audit.json")
    identity = read(ROOT / "energy-imaging/ee-runtime-automatic-default-run-identity.json")
    assert identity["SourceSha256"] == audit["sourceSha256"]
    formal_path = ROOT / "energy-imaging/ee-runtime-automatic-default.json"
    formal = read(formal_path)
    values = formal["Values"]
    certificate = values["FourierSamplingValidation"]
    assert formal["Outcome"] in (0, "Success") and certificate["Validated"]
    assert values["FieldCount"] == 3 and values["WavelengthNumber"] == 0
    assert values["MaximumDistanceMilliradians"] == 5
    assert certificate["RelativeRmsAccuracy"] == .001
    assert certificate["MaximumNominalPupilCells"] == 100_000_000
    assert all(step["PhaseResolved"] for step in certificate["Steps"][-2:])
    build = (ROOT / "logs/app-release.log").read_text(encoding="utf-8-sig")
    assert re.findall(r"^\s*(\d+) 个警告", build, re.M)[-1] == "0"
    assert re.findall(r"^\s*(\d+) 个错误", build, re.M)[-1] == "0"
    subprocess.run(["python", str(ROOT / "verify-audit.py")], check=True)
    galleries = []
    for directory in (GALLERY, GALLERY / "representative-six"):
        checks = json.loads(subprocess.check_output(
            ["node", str(GALLERY / "capture/verify-gallery.cjs"), str(directory)], encoding="utf-8"))
        corrections = []
        for lens in read(directory / "gallery-data.json")["lenses"]:
            for key, result in lens["results"].items():
                if not result.get("correction"):
                    continue
                images = {}
                for role in ("current", "originalCurrent", "native"):
                    if result.get(role):
                        path = (directory / result[role]).resolve()
                        images[role] = {"path": result[role], "sha256": hashlib.sha256(path.read_bytes()).hexdigest()}
                corrections.append({"lens": lens["name"], "analysis": key, "id": result["correction"]["id"],
                                    "images": images, "evidence": result["correction"]["evidence"]})
        galleries.append({"directory": "." if directory == GALLERY else "representative-six", "checks": checks,
                          "corrections": corrections})
    gallery_receipt = {"date": "2026-11-21", "scope": "Gallery references and image identities only",
                       "correctionsManifestSha256": hashlib.sha256((GALLERY / "corrections.json").read_bytes()).hexdigest(),
                       "galleries": galleries}
    (GALLERY / "corrections-verification.json").write_text(json.dumps(gallery_receipt, ensure_ascii=False, indent=2), encoding="utf-8")
    receipt = {"date": "2026-11-21", "reviewedCount": audit["reviewedCount"],
               "sourceSha256": audit["sourceSha256"], "dispositionCounts": audit["dispositionCounts"],
               "defaultReleaseBuild": {"status": "passed", "warnings": 0, "errors": 0, "evidence": "logs/app-release.log"},
               "earlierBuildAttempts": {"logs/build-stage5-lock.log": "Concurrent compiler held the Core intermediate DLL; this attempt failed before the final successful build.",
                                        "logs/build-stage8-nuget-audit.log": "Build succeeded with NU1900 because the package-audit source was unavailable; the final build is recorded separately."},
               "directAssertions": {"geometry": "geometry/verification.json", "diffraction": "diffraction/checks.json",
                                    "energyWorkflow": "energy-imaging/checks.json", "energyBounded": "energy-imaging/checks-bounded.json",
                                    "energyPixelAndSpectral": "energy-imaging/checks-pixel-spectral.json",
                                    "energyFactoryGuards": "energy-imaging/checks-factory-guards.json"},
               "formalEnergyRuntime": {"evidence": "energy-imaging/ee-runtime-automatic-default.json",
                                       "identity": "energy-imaging/ee-runtime-automatic-default-run-identity.json",
                                       "build": "logs/app-release-formal-numeric.log",
                                       "subsequentChange": "Only the energy axis quantity label was shortened; typed units and all numeric arrays were preserved for the final panel replay.",
                                       "certificate": certificate},
               "imageAndReviewIntegrity": "image-and-review-verification.json", "galleries": [x["checks"] for x in galleries],
               "vstest": "Geometry testhost did not connect in 90 seconds; no complete VSTest pass claimed.",
               "nativeNumericalAcceptance": "No new native arrays or 95-lens matrix. RMS field-map residual and missing native captures remain explicit in the report."}
    (ROOT / "verification.json").write_text(json.dumps(receipt, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({"reviewed": audit["reviewedCount"], "galleries": [x["checks"] for x in galleries]}, ensure_ascii=False))


if __name__ == "__main__":
    main()
