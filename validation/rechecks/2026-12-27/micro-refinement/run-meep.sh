#!/usr/bin/env bash
# Same invocation and flux controls as ../../2026-12-20/s4-meep-source/run-reference.sh.
set -euo pipefail
export LC_ALL=C OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1 GUILE_AUTO_COMPILE=0
export ranks="${3:-1}"
if ! [[ "$ranks" =~ ^[1-9][0-9]*$ && "${2:-4}" =~ ^[1-9][0-9]*$ ]]; then
    echo 'Expected positive case and MPI process counts' >&2
    exit 2
fi
cd "$1"
meep --version > version.txt 2>&1
if (( ranks > 1 )); then
    grep -q 'Using MPI version' version.txt || { echo 'Install the MPI build of Meep' >&2; exit 1; }
    mpirun --version >> version.txt
fi
run_one() (
    set -euo pipefail
    cd "$1"
    nm="${1%%-*}"
    cp ../version.txt version.txt
    echo "$(date -u +%T) $1 starting"
    if (( ranks == 1 )); then
        nice -n 10 stdbuf -oL -eL meep "nm=$nm" model.ctl > meep.log 2>&1 || { tail -20 meep.log; exit 1; }
    else
        # All ranks must evaluate get-fluxes. Only the first writes the Scheme output.
        mpirun --bind-to none --mca btl self,vader -np "$ranks" bash -ec '
            if [[ "$OMPI_COMM_WORLD_RANK" != 0 ]]; then exec > /dev/null; fi
            exec stdbuf -oL -eL meep "nm=$1" model.ctl
        ' _ "$nm" > meep.log 2> errors.log || { tail -20 errors.log meep.log; exit 1; }
        grep -q "^Using MPI version .*, $ranks processes" meep.log || exit 1
    fi
    grep '^wave,' meep.log > waves.csv
    echo "$(date -u +%T) $1 $(tail -1 waves.csv)"
)
export -f run_one
for path in {568,573,574}-120-s {568,573,574}-120-p {568,573,574}-60-{s,p}; do
    [[ -f "$path/model.ctl" ]] || continue
    if [[ ! -e "$path/meep.log" ]]; then
        printf '%s\n' "$path"
    elif [[ ! -s "$path/waves.csv" ]]; then
        echo "Incomplete run in $path. Use a fresh directory for this case." >&2
        exit 1
    fi
done | xargs -r -n1 -P"${2:-4}" bash -ec 'run_one "$1"' _
