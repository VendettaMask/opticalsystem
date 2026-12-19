#!/usr/bin/env bash
# Run on a disposable Ubuntu host with meep, curl, g++, make, liblua5.2-dev,
# liblapack-dev and libblas-dev.
set -euo pipefail
export LC_ALL=C OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1
revision=7fd00a231610bff51f5c7de5f723e3956eab7453
sha256=aca604e727d1dc42029a01b9b3362a9912ee795c7408372fff9aff67c9b4d487
root=$PWD
mkdir results
work=$(mktemp -d "$root/work.XXXXXX")
group=${1:-all}
if [[ "$group" == s4-* ]]; then
    echo "$revision" > results/s4-revision.txt
    curl -fsSL --retry 3 "https://codeload.github.com/victorliu/S4/tar.gz/$revision" -o "$work/S4.tar.gz"
    echo "$sha256  $work/S4.tar.gz" | sha256sum -c -
    tar -xzf "$work/S4.tar.gz" --strip-components=1 -C "$work"
    make -C "$work" objdir
    make -C "$work" -j2 build/S4
    scripts=("inputs/$group.lua")
    for file in "${scripts[@]}"; do
        id=$(basename "$file" .lua)
        echo "S4 $id"
        "$work/build/S4" "$file" > "results/$id-S4.csv"
        test -s "results/$id-S4.csv"
    done
fi
[[ "$group" != s4-* ]] || exit 0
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
        test -s "$root/results/$name.csv" || { tail -50 meep.log; exit 255; }
        echo "$name $(cat "$root/results/$name.csv")"
    )
}
export root work
export -f run_one
awk -v g="$group" '$1==g {print $2,$3,$4}' inputs/controls.txt > "$work/list"
test -s "$work/list"
xargs -a "$work/list" -n3 -P2 bash -eu -o pipefail -c 'run_one "$@"' _
test "$(find results -name '*.csv' | wc -l)" = "$(wc -l < "$work/list")"
