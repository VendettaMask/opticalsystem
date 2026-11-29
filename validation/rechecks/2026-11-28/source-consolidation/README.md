# Project source consolidation — 2026-11-28

`D:/Projects/opticalsystem` is now the only active source/build directory. The newer `opticalsystem-ci-repair-20261121` working tree was combined with the older checkout's pending changes and renamed to that canonical path. Both other writing conversations completed their current writes/tests and explicitly handed over before the migration. No user App GUI was opened or terminated.

## Preservation and decisions

The newer Git history already includes the old `fad8288e` HEAD; the retained HEAD remains `061bac2d`. No source commit, stage, reset or publication was performed. Pending work remains pending.

The merge applied 103 combined text/translation files and copied 558 independently added files. Already integrated changes were retained once. Later coordinate-return, scene, surface-interaction and prepared tracing behavior remained authoritative where older patches overlapped it. Continuous Model glass (GLAS 1) and discrete Substitute selection (GLAS 3) keep the newer importer contract; older tests using code 3 as a continuous model were corrected to exercise code 1, while original sample bytes remain unchanged and unsupported selection stays explicitly recorded. Typed snapshot/project gates retain the newer version 32 and coordinate-return behavior.

The lens context menu retains all five commands, including the newer coordinate insertions, with the older language-update bindings extended to them. Equal-prefix translation templates now prefer the more specific literal suffix, correcting a mixed-language surface-properties title. The original early failing runs remain preserved; they are not counted as passes.

The original old checkout was moved intact to `D:/Projects/归档/项目合并/2026-11-28/opticalsystem-before-merge`, including its `.git`, ignored data, old binaries and divergent generated reports. All **6,590** changed/added original files were hash-verified there with zero mismatches. The 5,899 old transient validation-runtime files (about 3.4 GB) were not reintroduced into the active source tree. Unique original bytes and the unmerged binary/history variants remain recoverable.

The newer checkout was moved as a complete directory, preserving ignored baseline material too. In particular, `.tmp/illumination-performance/before-core/OpticalSystemDesign.Core.dll` still has SHA-256 `F8037D487D90412E42884C0E3246E1636CA35C4C242B6D769CCF7E19B8DCAF5E`.

The temporary clone borrowed its Git objects from the old directory and had an absolute LFS storage setting. Immutable Git/LFS object files were linked into the canonical repository on the same volume; the obsolete alternate was removed and LFS uses its local default store. Connectivity was verified after removing the alternate. The active repository has no path dependency on the recovery archive; immutable hardlinks remain valid if the other name is removed. The recovery tree still retains its own original object names.

## Functional verification

The normal canonical Release build completed with **0 warnings and 0 errors**. Latest outcomes across [canonical suite](results/canonical-source.trx), [final focused corrections](results/canonical-final-fixes.trx) and [post-sync UI/layout checks](results/canonical-localization-final.trx) give **179 distinct passing C# cases**, with no latest failure or skip. The final UI/layout run passed 46 cases after synchronizing the generated catalog: 4,656 translations / 4,133 extracted occurrences, zero missing entries and zero errors. These cover the merged menu/localization behavior, import/dependency persistence, phase/power/cache contracts and actual opening of all 95 packaged prescriptions / 464 windows, including complete dock tree directions, groups, proportions, tab ordering and active tabs. They are functional regressions, not the full optical precision matrix or native GUI pixel acceptance.

The [14 source-aware launcher controls and 8 output guards](../local-auto-build/README.md) passed separately. Final `.cmd --check`, stable entry, shortcuts and `.staropt` association all select the canonical output. An unchanged preparation skips compilation; a changed source must build and verify before launch.

The [illumination-performance handoff](../illumination-full-performance/HANDOFF.md) remains a separate scope: its later mirror-field reuse and final RGB/phase comparisons were not promoted to numerical acceptance by this directory merge. Its code, reference baseline, measurements and remaining work were preserved.

Machine-readable records: [final receipt](receipt.json), [original archive verification](archive-verification.json), [file decisions](merge-ledger.json), [latest test outcomes](latest-tests.json), [Git independence](git-independence.json). Recovery records and the original before-merge patches are stored beside the recovery tree under `merge-records`.
