# Windows root command launcher — 2026-11-28

The Explorer screenshot identified `D:/Projects/opticalsystem/Run-OpticalSystemDesign.cmd`, which had been missed when the desktop/Start Menu and project file entries were unified. It still rebuilt its own old checkout on each invocation. The active checkout's root command had the same build-on-launch policy.

Both `.cmd` files now prefer their parent workspace's `Start-OpticalSystemDesign.ps1`. Without that configured entry, a checkout uses its own `scripts/local-desktop.ps1`. Once an entry is selected, failure is returned directly; the launcher never tries another build after that failure. Normal invocation starts; `--check` verifies only. There is no restore, clean, build or SDK search in this launch command. Windows PowerShell receives its own system module path so a PowerShell 7 parent cannot break basic commands through inherited module discovery settings.

Original script bytes are backed up outside the repository in `D:/Projects/.opticalsystem-local/cmd-entry-backups/`. The macOS `.command` retains its existing platform workflow.

Both actual `.cmd --check` runs selected `D:/Projects/opticalsystem-ci-repair-20261121` and reported 95 sample profiles / 464 recorded windows. Receipts: [older checkout command](opticalsystem-check.json), [active checkout command](opticalsystem-ci-repair-20261121-check.json). Neither run opened a GUI or compiled the application.

All 5 scoped checks passed: configured-workspace precedence, local entry use when unconfigured, nonzero failure propagation without fallback, missing-entry rejection, and a separate architecture check retaining the macOS restore-before-clean policy while verifying the Windows command has no compilation path. The process cases use spaces/ampersands in paths, a sparse PATH and an incompatible inherited module path. See [final TRX](cmd-entry-verified.trx).

The first real command probe exposed module-path inheritance affecting Windows PowerShell; the launcher now sets its own system module directory. The two early test runs also showed that PowerShell error formatting could truncate the fixture's failure marker after a long temporary path. The fixture now writes its fixed marker directly to stderr and still requires exit code 23 and no local fallback. Earlier failures remain in `cmd-entry.trx` and `cmd-entry-final.trx`; neither is reported as a pass.
