#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1
root=$PWD
mkdir results
work=$(mktemp -d "$root/work.XXXXXX")
group=$1
meep --version > "results/$group-version.txt" 2>&1
run_one() {
    local id=$1 pol=$2 nm=$3
    local name="$id-$pol-$nm"
    mkdir "$work/$name"
    (
        cd "$work/$name"
        cp "$root/inputs/$id-$pol.ctl" model.ctl
        meep "nm=$nm" model.ctl > meep.log 2>&1 || { tail -55 meep.log; exit 255; }
        sed -n 's/^wave,//p' meep.log > "$root/results/$name.csv"
        test "$(wc -l < "$root/results/$name.csv")" = 1 || { tail -50 meep.log; exit 255; }
        echo "$name $(cat "$root/results/$name.csv")"
    )
}
export root work
export -f run_one
category=${group%-*}
case "$group" in *-a) nm_list="450 500 550";; *-b) nm_list="600 650";; *-c) nm_list="700 750";; *) nm_list="450 500 550 600 650 700 750";; esac
while read -r sub id; do
    if [[ "$category" == "$sub" ]]; then
        for nm in $nm_list; do
            for pol in p s; do echo "$id $pol $nm"; done
        done
    fi
done < inputs/cases.txt > "$work/list"
test -s "$work/list"
xargs -a "$work/list" -n3 -P2 bash -eu -o pipefail -c 'run_one "$@"' _
test "$(find results -name '*.csv' | wc -l)" = "$(wc -l < "$work/list")"
