#!/usr/bin/env bash
# Same prism, excitation and time window as in observe.sh. Sample both cuts.
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
dest=$(realpath -m "$1")
mkdir -p "$dest"
export LC_ALL=C OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1 GUILE_AUTO_COMPILE=0
meep --version > "$dest/version.txt" 2>&1
grep -q 'Meep 1.25.0,' "$dest/version.txt"
grep -q 'libctl 4.5.1' "$dest/version.txt"
for res in 200 100; do
    mkdir "$dest/dense-$res"
    (
        cd "$dest/dense-$res"
        cp "$src/device.ctl" .
        meep res="$res" refine=1 device.ctl > "$dest/dense-$res.log" 2>&1
    )
done
