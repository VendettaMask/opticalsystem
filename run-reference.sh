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
if [[ $# == 1 ]]; then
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
