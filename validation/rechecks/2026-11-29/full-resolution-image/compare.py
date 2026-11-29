"""Compare lossless RGB samples in detector order. No registration or exposure fit."""
from pathlib import Path
import json
import numpy as np
from PIL import Image

root = Path(__file__).resolve().parent


def read_rgb(path):
    with Image.open(path) as source:
        assert source.size == (640, 480), (path, source.size)
        return np.array(source.convert("RGB"), dtype=np.int16)


def metrics(delta):
    border = np.ones(delta.shape[:2], dtype=bool)
    border[16:-16, 16:-16] = False
    return {
        "pixels": delta.shape[0] * delta.shape[1],
        "rgb_values": delta.size,
        "mae": float(delta.mean()),
        "mae_rgb": delta.mean(axis=(0, 1)).tolist(),
        "outer_16px_mae": float(delta[border].mean()),
        "outer_16px_mae_rgb": delta[border].mean(axis=0).tolist(),
        "interior_mae": float(delta[~border].mean()),
        "rmse": float(np.sqrt(np.square(delta, dtype=np.float64).mean())),
        "p95": float(np.percentile(delta, 95)),
        "p99": float(np.percentile(delta, 99)),
        "maximum": int(delta.max()),
        "identical_rgb_pixels": int(np.all(delta == 0, axis=2).sum()),
    }


results = {}
for design in ("Binocular_System", "Beam Expander"):
    rows = results[design] = {}
    for mode in ("photo-on", "photo-off", "photo-none"):
        reference = read_rgb(root / "native" / design / (mode + ".png"))
        rows[mode] = {}
        for build in ("baseline", "corrected"):
            actual = read_rgb(root / build / design / (mode + ".png"))
            delta = np.abs(actual - reference)
            rows[mode][build] = metrics(delta)
            if build == "corrected" and mode == "photo-on":
                Image.fromarray(delta.astype(np.uint8)).save(root / build / design / "absolute-difference.png")
    assert np.array_equal(read_rgb(root / "native" / design / "photo-on.png"),
                          read_rgb(root / "native" / design / "photo-off.png"))

(root / "comparison.json").write_text(json.dumps(results, indent=2) + "\n", encoding="utf-8")
