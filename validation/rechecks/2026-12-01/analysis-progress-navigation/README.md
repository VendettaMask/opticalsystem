# Analysis feedback and upper view menu — 2026-12-01

The final view dropdown is beside Settings in the upper native command row for both 3D Layout and Solid Model, at every pane size. The lower floating entry was removed following the user's final placement correction. Camera, drawing scale, physical data, material legend and export policies remain independent of this UI change.

Standard sequential/non-sequential analysis pages and material analyses use the shared calculation card after 500 ms, with phase, elapsed time and real cancellation. Fast calculations finish without flashing the card. Known work uses current-phase counts: spot field/wavelength batches, polarization grid rows and direct Huygens image rows. Other phases remain indeterminate; there is no timer-estimated overall percentage. Reports are throttled/coalesced and guarded by run generation. Cancelling preserves the previous result. Material computation runs off the UI thread.

## Verified functionality

- `completed.trx` / `completed.log`: 97 passed, 0 failed, 0 skipped, using the default Release output. Covers actual service progress and numerical equality with/without observers, cancellation, shared UI state, settings and result-page regression, 10 view/menu theme-language-width/font cases, Solid Model, materials and accessibility.
- `progress/`: real Skia calculation-card captures in all five themes, Chinese/English/Japanese, 420/900 DIP, 100/150/200% rendering. The card's native cancel button was physically clicked; old results and subsequent rerun were checked.
- `navigation-header/`: current upper-toolbar placement and actual popup captures. Native click/Space, seven checked directions, free rotation, fit, resize and global Fit/100% are exercised without modifying the source scene or workspace revision.

## Development findings and scope

The first visual pass exposed default 14-DIP popup fonts; menu opening now applies shared DisplayTypography. The card initially duplicated progress/cancel in the narrow toolbar; the toolbar now retains only its concise status, with progress and Stop in the card. Test cleanup now restores theme before language, and report assertions compare against the existing localized-report contract instead of raw untranslated source.

The broader source audit `LongRunningPanelsUseSharedOperationStatusBar` still reports five pre-existing standalone declarations outside the changed analysis controls. `existing-audit.json` verifies those declarations in HEAD; `final.trx` retains the failure. The audit was not weakened, and this is not an all-suite-pass claim. Earlier failed runs and the 7 image checks skipped without the required capture environment are superseded by the explicit final runs below. No full optical precision matrix or foreground/native desktop acceptance was performed.

## Final export runs

`viewer-export.trx`: 6/6 real Skia viewer exports pass for 2D, 3D Layout and Solid Model, including narrow panes, focus and settings exclusion. `analysis-export.trx`: 14/14 real Skia analysis exports pass for standard/spot/PSF/wavefront and cardinal views, narrow panes and scaled frames. These ran in separate processes with their required capture environment enabled; none skipped. The final functional total is **117 passed, 0 failed, 0 skipped** across the three maintained runs. The pre-existing source-audit exception above is reported separately.

## Default Release delivery

`release-prepare.log` validates the normal checkout output: current source receipt, 95 sample workspaces and 464 window definitions. `binary-identities.json` confirms exact Core/Application/App equality between the product and tested output. Prepare and read-only Verify succeeded; the desktop was not opened or closed. Localization check: 5,040 translations / 4,355 UI occurrences, no missing entries or errors. Source whitespace checks passed.

The obsolete lower-navigation captures were retired after the final upper-placement screenshots and tests superseded them; their file hashes and reason are retained in `retired-lower-navigation.json`.
