#!/usr/bin/env bash
# Reuse controls 17 at each integer wavelength without changing the time window.
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
dest=$(realpath -m "$1")
mkdir -p "$dest"
export src dest LC_ALL=C OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1 GUILE_AUTO_COMPILE=0
meep --version > "$dest/version.txt" 2>&1
grep -q 'Meep 1.25.0,' "$dest/version.txt"
run_case() (
    set -euo pipefail
    nm=${1%-*}
    pol=${1#*-}
    mkdir "$dest/$1"
    cd "$dest/$1"
    sed "s/(define probe-wavelength 600)/(define probe-wavelength $nm)/" \
        "$src/../micro-meep/native/17-long-$pol.ctl" > model.ctl
    grep -q "(define probe-wavelength $nm)" model.ctl
    meep model.ctl > meep.log 2>&1 || { tail -15 meep.log; exit 1; }
    grep -q "^pulse,$nm," meep.log
    cp meep.log "$dest/$1.log"
)
workers=${2:-8}
[[ "$workers" =~ ^[1-9][0-9]*$ ]] || exit 2
pending=0
result=0
for model in {450..750}-{p,s}; do
    if (( pending >= workers )); then
        wait -n || result=1
        pending=$((pending-1))
    fi
    run_case "$model" &
    pending=$((pending+1))
done
while (( pending > 0 )); do
    wait -n || result=1
    pending=$((pending-1))
done
exit "$result"
