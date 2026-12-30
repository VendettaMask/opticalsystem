#!/usr/bin/env bash
# Run in a fresh directory. Source scripts are independent of the product.
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
dest=$(realpath -m "$1")
mkdir -p "$dest"
export src dest LC_ALL=C OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1 GUILE_AUTO_COMPILE=0
meep --version > "$dest/version.txt" 2>&1
grep -q 'Meep 1.25.0,' "$dest/version.txt"
run_case() (
    set -euo pipefail
    mkdir "$dest/$1"
    cd "$dest/$1"
    case "$1" in
        long-*)
            IFS=- read -r _ nm pol <<< "$1"
            sed "s/(define probe-wavelength 600)/(define probe-wavelength $nm)/" \
                "$src/../micro-meep/native/17-long-$pol.ctl" > model.ctl
            grep -q "(define probe-wavelength $nm)" model.ctl ;;
        *) cp "$src/$1.ctl" model.ctl ;;
    esac
    meep model.ctl > "$dest/$1.log" 2>&1 || { tail -15 "$dest/$1.log"; exit 1; }
)
export -f run_case
printf '%s\n' pillar air array grid long-{450,600,750}-{p,s} | xargs -P "${2:-4}" -n 1 bash -ec 'run_case "$1"' _
