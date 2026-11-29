"""Compare the plotted matrix coordinates and RGB samples with the saved OpticStudio captures."""
from pathlib import Path
import json
import numpy as np
from PIL import Image

root = Path(__file__).resolve().parent
summary = {}
for lens, primary in [("Binocular_System", 2), ("Beam Expander", 1)]:
    reference = root / "native" / lens
    output = root / "workbench" / lens
    rays = np.loadtxt(reference / "spot-rays.csv", delimiter=",", skiprows=1, ndmin=2)
    plotted = np.loadtxt(output / "spots.csv", delimiter=",", skiprows=1, ndmin=2)
    configurations = np.unique(rays[:, 0])
    fields = np.unique(rays[:, 1])
    waves = np.unique(rays[:, 2])
    cells = []
    for configuration in configurations:
        for field in fields:
            cell = rays[(rays[:, 0] == configuration) & (rays[:, 1] == field)]
            chief, = cell[(cell[:, 2] == primary) & (cell[:, 3] == 0) & (cell[:, 4] == 0)]
            origin = np.arctan2(chief[5:7], chief[9]) * 1000
            maximum = 0
            accepted = 0
            workbench_only = 0
            for wave in waves:
                band = cell[cell[:, 2] == wave]
                values = plotted[(plotted[:, 0] == configuration) & (plotted[:, 1] == field) & (plotted[:, 2] == wave)]
                valid = (band[:, 7] == 0) & (band[:, 8] == 0)
                xy = np.arctan2(band[valid, 5:7], band[valid, 9:10]) * 1000 - origin
                # Input order follows the pupil launch order, including vignetting exclusions.
                if len(values) == len(band):
                    workbench_only += int((~valid).sum())
                    values = values[valid]
                if len(values) != len(xy):
                    raise ValueError(f"Unmatched pupil indices for {lens}, {configuration}, {field}, {wave}")
                accepted += len(xy)
                if len(xy):
                    maximum = max(maximum, float(np.abs(xy - values[:, 4:6]).max()))
            cells.append(dict(configuration=int(configuration), field=int(field), coordinatesCompared=accepted,
                              maxAxisDifferenceMrad=maximum, workbenchOnly=workbench_only))
    images = []
    for illumination in [True, False]:
        native = reference / ("image-matched.png" if illumination else "image-no-ri-matched.png")
        product = output / f"image-1-{illumination}.png"
        a = np.array(Image.open(product).convert("RGB"), dtype=float)
        b = np.array(Image.open(native).convert("RGB"), dtype=float)
        if a.shape != b.shape:
            raise ValueError(f"Unequal detector sizes {a.shape} and {b.shape}")
        difference = a - b
        images.append(dict(relativeIllumination=illumination, width=a.shape[1], height=a.shape[0],
                           meanAbsoluteError=float(np.abs(difference).mean()),
                           rootMeanSquareError=float(np.sqrt(np.mean(difference ** 2))),
                           correlation=float(np.corrcoef(a.ravel(), b.ravel())[0, 1])))
    summary[lens] = dict(matrix=cells, image=images)

(root / "comparison.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
for lens, result in summary.items():
    print(lens, "points", sum(c["coordinatesCompared"] for c in result["matrix"]),
          "max axis difference (mrad)", max(c["maxAxisDifferenceMrad"] for c in result["matrix"]),
          "workbench only", sum(c["workbenchOnly"] for c in result["matrix"]), result["image"])

