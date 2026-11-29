"""Recalculate full-frame errors and the right-edge detail from the unmodified RGB exports."""
import json
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib import font_manager
from matplotlib.colors import Normalize
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent
PREVIOUS = ROOT.parent / "full-resolution-image"


def read(path, size):
    with Image.open(path) as image:
        assert image.size == size, (path, image.size)
        return np.array(image.convert("RGB"), dtype=np.int16)


def summarize(local, native):
    errors = np.abs(local - native)
    maximum = int(errors.max())
    peaks = [
        dict(x=int(x), y=int(y), channel="RGB"[c], workbench=int(local[y, x, c]),
             zemax=int(native[y, x, c]))
        for y, x, c in np.argwhere(errors == maximum)
    ]
    frame = np.ones(errors.shape[:2], dtype=bool)
    frame[16:-16, 16:-16] = False
    return dict(
        pixels=local.shape[0] * local.shape[1], channel_values=local.size,
        maximum=maximum, peaks=peaks, mae=float(errors.mean()),
        right16_mae=float(errors[:, -16:].mean()), perimeter16_mae=float(errors[frame].mean()),
        rmse=float(np.sqrt(np.mean(errors.astype(float) ** 2))),
        channel_mae=errors.mean(axis=(0, 1)).tolist(),
        percentiles=dict(zip(["P95", "P99"], np.percentile(errors, [95, 99]).tolist())),
    )


def impulse_support(path):
    # The green spot of the central source impulse at (320, 240) is separated
    # from other impulses by more than the 41 x 41 examination window.
    image = read(path, (640, 480))
    rows, cols = np.nonzero(image[220:261, 300:341, 1])
    return dict(dx=[int(cols.min()-20), int(cols.max()-20)],
                dy=[int(rows.min()-20), int(rows.max()-20)])


def compare(name):
    target = ROOT / name
    local = [read(PREVIOUS / "corrected" / name / "photo-on.png", (640, 480)),
             read(target / "after.png", (640, 480))]
    ref = read(target / "native-auto.png", (640, 480))
    assert np.array_equal(ref, read(PREVIOUS / "native" / name / "photo-on.png", (640, 480)))
    report = {}
    for stage, arr in zip(["before", "after"], local):
        report[stage] = summarize(arr, ref)
        Image.fromarray(np.abs(arr - ref).astype(np.uint8)).save(target / f"diff-{stage}.png")
    x, y = report["before"]["peaks"][0]["x"], report["before"]["peaks"][0]["y"]
    same = read(target / "native-640.png", (640, 480))
    wide = read(target / "native-704.png", (704, 544))
    sides = read(target / "sides-640.png", (640, 480))
    sides_wide = read(target / "sides-704.png", (704, 544))
    local_same = read(target / "workbench-640.png", (640, 480))
    local_wide = read(target / "workbench-704.png", (704, 544))
    report["detector_control"] = dict(
        xy=[x, y], wide_xy=[x+32, y+32],
        auto_before=local[0][y, x].tolist(), auto_after=local[1][y, x].tolist(),
        native_auto=ref[y, x].tolist(), native_640=same[y, x].tolist(),
        native_704=wide[y+32, x+32].tolist(), sides_640=sides[y, x].tolist(),
        sides_704=sides_wide[y+32, x+32].tolist(),
        workbench_640=local_same[y, x].tolist(), workbench_704=local_wide[y+32, x+32].tolist(),
        workbench_same_position_all_channel_max=int(np.abs(local_wide[32:512, 32:672] - local_same).max()),
    )
    report["green_impulse_support"] = {
        "before": impulse_support(target / "impulse-before.png"),
        "after": impulse_support(target / "impulse-after.png"),
        "zemax": impulse_support(PREVIOUS / "native" / name / "impulse.png"),
    }
    return report


def draw(reports):
    # Preserve actual integer grey levels throughout. Transpose just this detail
    # view so that all 480 detector rows are legible along the horizontal axis.
    labels = ["Binocular", "Beam expander"]
    stages = ["Before", "After"]
    xlabel, ylabel, scale_label = "Detector row y", "Column x", "Absolute error (8-bit levels)"
    title = "Right edge of the 640 × 480 detector"
    fonts = {f.name for f in font_manager.fontManager.ttflist}
    if "Microsoft YaHei" in fonts:
        plt.rcParams["font.family"] = "Microsoft YaHei"
        labels, stages = ["双筒望远镜", "扩束镜"], ["修复前", "修复后"]
        xlabel, ylabel, scale_label = "探测器行号 y", "列号 x", "单通道绝对误差（8 位灰阶）"
        title = "640 × 480 全图对照  /  右侧 32 列"
    fig, axes = plt.subplots(2, 2, figsize=(11.6, 5.4), layout="constrained")
    fig.suptitle(title, weight="bold", size=16)
    vmax = max(r[stage]["maximum"] for r in reports.values() for stage in ["before", "after"])
    norm = Normalize(0, vmax)
    for i, (lens, report) in enumerate(reports.items()):
        for j, stage in enumerate(["before", "after"]):
            ax = axes[i, j]
            diff = read(ROOT / lens / f"diff-{stage}.png", (640, 480))
            im = ax.imshow(diff[:, -32:].max(axis=2).T, extent=(-.5, 479.5, 607.5, 639.5),
                           aspect="auto", interpolation="nearest", cmap="inferno",
                           origin="lower", norm=norm)
            peak = report[stage]["peaks"][0]
            ax.scatter(peak["y"], peak["x"], marker="o", facecolors="none",
                       edgecolors="#00dbd9", s=75, linewidths=1.6, clip_on=False)
            ax.set_title(f'{labels[i]}  ·  {stages[j]}     |     max {report[stage]["maximum"]}', loc="left")
            ax.set_xticks([0, 120, 240, 360, 479])
            ax.set_yticks([608, 624, 639])
            ax.set_xlabel(xlabel)
            if j == 0:
                ax.set_ylabel(ylabel)
    fig.colorbar(im, ax=axes, shrink=.86, label=scale_label)
    fig.savefig(ROOT / "right-edge-before-after.png", dpi=145)
    plt.close(fig)


if __name__ == "__main__":
    reports = {name: compare(name) for name in ["Binocular_System", "Beam Expander"]}
    (ROOT / "comparison.json").write_text(json.dumps(reports, indent=2) + "\n", encoding="utf-8")
    draw(reports)
