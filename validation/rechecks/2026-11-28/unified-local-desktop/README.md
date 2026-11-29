# Unified local desktop build and launch — 2026-11-28

The active source checkout is `D:/Projects/opticalsystem-ci-repair-20261121`. Both building and starting now select its normal `src/OpticalSystemDesign.App/bin/Release/net10.0` output. No extra runtime copy, installer, release publication or optical algorithm change was made for this task.

## Observed old entries and correction

- Desktop and Start Menu application shortcuts pointed to the installed `versions/1.0.4-win-x64-4b652dcc29a8/OpticalSystemDesign.App.exe`.
- The `.staropt` open command pointed to `D:/Projects/opticalsystem/src/OpticalSystemDesign.App/bin/Release/net10.0/OpticalSystemDesign.App.exe`.
- Both application shortcuts now invoke `D:/Projects/Start-OpticalSystemDesign.ps1` through the built-in Windows PowerShell host. The project open command now selects the active checkout's App host through its existing headless registration command. The uninstall shortcut and existing application settings were not changed.
- `D:/Projects/.opticalsystem-local/active.json` selects the current source. The original shortcut bytes/properties and registry exports are retained in its adjacent dated `shortcuts-*` and `associations-*` directories. No application GUI was started or stopped.

## Routine commands

```powershell
& D:/Projects/Build-OpticalSystemDesign.ps1
& D:/Projects/Start-OpticalSystemDesign.ps1 -VerifyOnly
& D:/Projects/Start-OpticalSystemDesign.ps1
```

Build is explicit. Start checks the last successful build without compiling, searching for a different executable or falling back to an installed/old build. A pending/interrupted build, mismatched source/output identity, changed/missing runtime file or missing/mismatched sequential sample profile blocks launch. Another running build is reported, never killed. Source changes require an explicit build; the receipt describes built files, not unpublished edits.

## Scoped verification

The real `scripts/local-desktop.ps1 -Action Build` completed against the normal Release output: 0 warnings and 0 errors. Its ignored local `artifacts/local-desktop/build.json` records the exact build and runtime file hashes, rather than committing another runtime payload.

`scripts/tests/local-desktop.tests.ps1` ran under Windows PowerShell 5.1, the same host selected by the shortcuts. All 8 checks passed: real output verified and 7 invalid states rejected (no receipt, interrupted build, other checkout, changed assembly, missing host, added stale assembly, missing workspace catalog). Tests did not start a desktop UI. This also verified that receipts made under PowerShell 7 can be consumed by Windows PowerShell 5.1 despite their different filename collation behavior.

The two focused C# tests passed with zero skips. `AllPackagedPrescriptionsOpenTheirOwnSavedWindows` actually opens all 95 packaged prescriptions and checks all 464 windows, independent instance IDs, the complete dock tree's directions/grouping/proportions, tab order and selected tabs, plus captured settings controls. `TiltedImagePlaneRestoresDistinctImageWindowsAndTheRecordedDockGroups` additionally checks independent image windows, setting isolation and saved-layout round trips. See [TRX](results/sample-workspaces.trx).

These are functional workspace checks, not a new optical accuracy certification or native GUI pixel comparison. Unsupported source windows retain their existing explicit placeholders.

Final receipts: [active entry and file identities](entry-audit.json), [stable entry verification](verified-entry.json), [launcher regression checks](launcher-checks.json). The application used by the headless C# tests has the same SHA-256 as the selected normal App output. Final process inventory showed no running App GUI; only the explicit headless registration maintenance command was invoked.
