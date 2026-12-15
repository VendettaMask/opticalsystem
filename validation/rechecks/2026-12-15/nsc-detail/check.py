"""Independent high precision material and angular checks for the two original designs."""
from decimal import Decimal as D, getcontext
import json
from pathlib import Path

here = Path(__file__).resolve().parent
getcontext().prec = 80
pi = D("3.1415926535897932384626433832795028841971693993751058209749445923078164062862089986")

def read(filename):
    return json.loads((here / filename).read_text(encoding="utf-8"), parse_float=D)

current = read("after.json")
scenes = read("scenes.json")
assert current["coreSha256"] == scenes["coreSha256"]
assert all(item["below"] == item["expectedBelow"] == 33 for item in current["azimuth"])
assert max(item["maximumError"] for item in current["solidAngle"]) < D("2e-15")
assert max(item["relativeError"] for item in current["transmission"]) < D("5e-16")
physical = {row["number"]: row for row in scenes["runs"] if row["kind"] == "physical"}
assert physical[6]["sourceHash"] == current["material"]["hash"]
assert physical[6]["expected"] == 150000 and physical[6]["cells"] == 250000
assert physical[103]["expected"] == 1000000 and physical[103]["cells"] == 10000
original = read("../../2026-12-13/ies-next/original.json")
assert original["asset"].upper() == current["photometry"]["hash"]
assert original["sha"].upper() == physical[103]["sourceHash"]
assert current["photometry"]["rays"] == original["rays"]
assert current["photometry"]["emittedInDarkBands"] == current["photometry"]["outOfRange"] == 0

glass, = current["material"]["rows"]
assert glass["Formula"] == "zemax formula 2"
coefficients = glass["Coefficients"]
wave = D(glass["wave"]) / 1000
squared = wave**2
n = (1 + sum(coefficients[i] * squared / (squared - coefficients[i + 1]) for i in [0, 2, 4])).sqrt()
a, b = glass["below"], glass["above"]
assert a["ThicknessMillimeters"] == b["ThicknessMillimeters"]
left, right = wave - a["WavelengthMicrometers"], b["WavelengthMicrometers"] - wave
transmission = (right * a["Transmission"] + left * b["Transmission"]) / (left + right)
attenuation = -transmission.ln() / a["ThicknessMillimeters"]
k = attenuation * wave / (4000 * pi)
native = read("../../2026-12-12/accuracy/optimization/native-transmission.json")
row, = (row for row in native if row["glass"] == "N-BK7" and row["wave"] == wave)
measured_five_mm = row["ratio"]
computed_five_mm = (-5 * attenuation).exp()
report = {
    "glass": glass["name"],
    "wavelengthMicrometers": wave,
    "n": n,
    "k": k,
    "transmission25mm": transmission,
    "absorptionPerMillimeter": attenuation,
    "nAbsoluteError": abs(D.from_float(float(glass["n"])) - n),
    "kAbsoluteError": abs(D.from_float(float(glass["k"])) - k),
    "transmission5mm": computed_five_mm,
    "archivedNativeTransmission5mm": measured_five_mm,
    "transmission5mmDifference": computed_five_mm - measured_five_mm,
}
assert report["nAbsoluteError"] < D("3e-16") and report["kAbsoluteError"] < D("1e-21")
interfaces = {}
for sample in current["fresnelInputs"]:
    assert sample["Formula"] == "formula 2" and sample["Coefficients"][0] == 0
    coefs = sample["Coefficients"][1:]
    for point in native:
        if point["glass"] != sample["name"]:
            continue
        z = point["wave"]**2
        index = (1 + sum(coefs[i] * z / (z - coefs[i + 1]) for i in [0, 2, 4])).sqrt()
        fresnel = 4 * index / (1 + index)**2
        interfaces.setdefault(point["wave"], {})[sample["name"]] = point["p1"] / fresnel - 1
assert len(interfaces) == 14 and all(len(series) == 3 for series in interfaces.values())
report["relativeFirstInterfaceResidualAt550nm"] = interfaces[wave]
report["maxSpreadAcrossThreeGlassesAt14Wavelengths"] = max(
    max(series.values()) - min(series.values()) for series in interfaces.values())
assert report["maxSpreadAcrossThreeGlassesAt14Wavelengths"] < D("2e-15")
(here / "material-check.json").write_text(json.dumps(report, default=str, indent=2) + "\n", encoding="utf-8")
