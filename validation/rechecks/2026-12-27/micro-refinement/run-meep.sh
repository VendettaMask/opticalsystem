#!/usr/bin/env bash
# Same invocation and flux controls as ../../2026-12-20/s4-meep-source/run-reference.sh.
set -euo pipefail
export LC_ALL=C OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1 GUILE_AUTO_COMPILE=0
cd "$1"
meep --version > version.txt 2>&1
run_one() (
    set -euo pipefail
    cd "$1"
    nm="${1%%-*}"
    echo "$(date -u +%T) $1 starting"
    nice -n 10 stdbuf -oL -eL meep "nm=$nm" model.ctl > meep.log 2>&1 || { tail -20 meep.log; exit 1; }
    grep '^wave,' meep.log > waves.csv
    echo "$(date -u +%T) $1 $(tail -1 waves.csv)"
)
export -f run_one
for path in {568,573,574}-120-s {568,573,574}-120-p {568,573,574}-60-{s,p}; do
    if [[ -f "$path/model.ctl" && ! -e "$path/meep.log" ]]; then printf '%s\n' "$path"; fi
done | xargs -r -n1 -P"${2:-4}" bash -ec 'run_one "$1"' _
