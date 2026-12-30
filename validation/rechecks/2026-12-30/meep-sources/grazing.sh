#!/usr/bin/env bash
# Reuse controls 07 at each integer wavelength without changing the time window.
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
    sed "s/(define probe-wavelength 450)/(define probe-wavelength $nm)/" \
        "$src/../micro-meep/native/07-450-$pol.ctl" > model.ctl
    grep -q "(define probe-wavelength $nm)" model.ctl
    cat >> model.ctl <<'SCM'
; Same monitor.cpp get_field readout as control 04 after the last sample step.
(for-each (lambda (pt)
  (display "point,") (display (vector3-z pt))
  (for-each (lambda (c)
    (let ((v (get-field-point c pt)))
      (display ",") (display (real-part v))
      (display ",") (display (imag-part v)))) (list Ex Ey Ez Hx Hy Hz))
  (newline)) (list (vector3 0 0 0.535) (vector3 0 0 -0.47)))
SCM
    meep model.ctl > meep.log 2>&1 || { tail -15 meep.log; exit 1; }
    grep -q "^grazing,$nm," meep.log
    [[ $(grep -c '^point,' meep.log) == 2 ]]
    cp meep.log "$dest/$1.log"
)
workers=${2:-6}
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
