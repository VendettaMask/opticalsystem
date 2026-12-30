#!/usr/bin/env bash
# Independent native runs, separate working directories for Meep HDF5 files.
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
dest=$(realpath -m "$1")
mkdir -p "$dest"
export LC_ALL=C OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1 GUILE_AUTO_COMPILE=0
meep --version > "$dest/version.txt" 2>&1
grep -q 'Meep 1.25.0,' "$dest/version.txt"
grep -q 'libctl 4.5.1' "$dest/version.txt"
for item in 0-50 1-50 2-50 0-100; do
    mkdir "$dest/$item"
    (
        cd "$dest/$item"
        cp "$src/device.ctl" .
        meep model="${item%-*}" res="${item#*-}" device.ctl > "$dest/$item.log" 2>&1
    )
done
mkdir "$dest/probes"
cd "$dest/probes"
cp "$src/probes.ctl" .
meep probes.ctl > "$dest/probes.log" 2>&1
