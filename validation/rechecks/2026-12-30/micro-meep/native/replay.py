"""Run the original Scheme inputs with serial Meep, outside the product."""
import csv
import hashlib
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def rows(name, stdout):
    stem, pol = name.rsplit("-", 1)
    steps = re.findall(r"run [0-9]+ finished at t = [^ ]+ [(]([0-9]+) timesteps[)]", stdout)
    if stem in ("13-pulse", "17-long"):
        (data,) = [line.split(",")[1:] for line in stdout.splitlines() if line.startswith("pulse,")]
        long_run = stem == "17-long"
        require(steps == ["82659" if long_run else "17804"] * 2 and data[0] == "600", name)
        return ("long" if long_run else "pulse"), [[data[0], pol, *steps, *data[1:]]]
    if stem.endswith("-width"):
        (data,) = [line.split(",")[1:] for line in stdout.splitlines() if line.startswith("width,")]
        require(steps == data[:1], name)
        return "width", [[stem[:2], *data]]
    if stem.endswith("-material"):
        points = [line.split(",")[1:] for line in stdout.splitlines() if line.startswith("material,")]
        require(steps == ["0"] and len(points) == 4, name)
        return "material", [[stem[:2], *v] for v in points]
    if stem == "08-trace":
        sample = [line.split(",")[1:] for line in stdout.splitlines() if line.startswith("sample,")]
        decay = re.findall(r"field decay\(t = ([^\)]+)\): (\S+) / (\S+) = (\S+)", stdout)
        require(steps == ["16662"] and len(sample) == 18 and len(decay) == 26, name)
        return "trace", [[pol, "sample", *v, "", "", ""] for v in sample] + [
            [pol, "decay", "", t, "", "", peak, maximum, ratio] for t, peak, maximum, ratio in decay]
    if stem.startswith("07-"):
        (data,) = [line.split(",")[1:] for line in stdout.splitlines() if line.startswith("grazing,")]
        require(steps == ["14847", "13994"] and data[0] == stem[3:], name)
        return "grazing", [[data[0], pol, *steps, *data[1:]]]
    if stem.startswith("04-"):
        require(steps == ["2100", "2400", "3100"], name)
        data = [line.split(",")[1:] for line in stdout.splitlines() if line.startswith("probe,")]
        require(len(data) == 15, name)
        return "fields", [[pol, *values] for values in data]
    if stem.startswith(("05-", "06-")):
        (data,) = [line.split(",")[1:] for line in stdout.splitlines() if line.startswith("phasor,")]
        require(steps == data[:1], name)
        return ("ridge" if stem.startswith("06-") else "phasor"), [[pol, *data]]
    (data,) = [line.split(",")[2:] for line in stdout.splitlines() if line.startswith("wave,600,")]
    t, r, a, b = data
    require(len(steps) == 2, name)
    return "meep", [[stem, pol, *steps, a, b, t, r]]


def main(target):
    target.mkdir(parents=True, exist_ok=False)
    env = dict(os.environ, LC_ALL="C", OMP_NUM_THREADS="1", GUILE_AUTO_COMPILE="0")
    info = subprocess.run(["meep", "--version"], check=True, text=True, capture_output=True, env=env)
    version = info.stdout + info.stderr
    if "Meep 1.25.0" not in version or "libctl 4.5.1" not in version:
        raise RuntimeError(version)
    result = {key: [] for key in ("meep", "fields", "phasor", "ridge", "grazing", "trace", "material", "pulse", "width", "long")}
    checks = dict(line.split() for line in (HERE / "inputs.sha256").read_text().splitlines())
    for source in sorted(HERE.glob("[0-9][0-9]-*.ctl")):
        digest = hashlib.sha256(source.read_text(encoding="utf-8-sig").encode("utf-8")).hexdigest()
        require(checks.pop(digest, None) == source.name, source.name)
        print(source.name, flush=True)
        with tempfile.TemporaryDirectory() as work:
            (Path(work) / source.name).write_bytes(source.read_bytes())
            run = subprocess.run(["meep", "nm=600", source.name], cwd=work, env=env,
                                 text=True, stdout=subprocess.PIPE, check=True)
        key, samples = rows(source.stem, run.stdout)
        result[key].extend(samples)
    require(not checks, "Missing original input")
    for key, data in result.items():
        with (HERE / (key + ".csv")).open(encoding="utf-8-sig", newline="") as src:
            header, *original = csv.reader(src)
        if len(original) != len(data) or any(len(r) != len(header) for r in data):
            raise ValueError("Unexpected record count or layout in " + key)
        with (target / (key + ".csv")).open("w", encoding="utf-8", newline="") as f:
            csv.writer(f, lineterminator="\n").writerows([header, *data])


if __name__ == "__main__":
    main(Path(sys.argv[1]))
