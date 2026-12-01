# Slow-load feedback — 2026-12-01

File open/import, sequential/non-sequential examples, native/stock lens library opening, project save and saved workspace restoration share one delayed loading overlay per window. A compact native card shows the current operation and an indeterminate progress bar after 500 ms, with the existing theme surface, font and backdrop. Fast operations never show the card. No percentage or file-byte estimate is invented.

The loading host preserves underlying content and restores hit testing after success or failure. Keyboard commands are blocked during a main-window load; title-bar close remains separate. Overlapping/nested operations share the card and cannot dismiss a newer pending operation. Closing the window stops its display timers and prevents late visual updates. The import's existing cancellation and source-identity check remain, and application document opening retains revision/generation validation before atomic replacement.

OpticalDocumentService dispatches the read/parse delegate through Task.Run, including synchronously completed cache reads. Non-sequential import application also runs off the UI thread; Avalonia UI creation and workspace restoration remain on the dispatcher.

## Evidence

`final.trx` / `final.log`: **75 passed, 0 failed, 0 skipped**, in the normal Release output. Covers five themes, three languages, 420/900 DIP, 100/150/200% rendering, the 500-ms no-flash threshold, overlap/failure/close cleanup, a real main-window file-open entry, blocked Ctrl+S while loading, background cached reading, direct NSC import/owner-close cancellation, atomic open/save/recovery, startup, workspace session/divider and existing analysis progress.

`screenshots/` contains actual Skia native captures including `main-window-opening.png`. These are off-screen renders, not foreground desktop acceptance. No full precision matrix was run.

The first test pass selected every TextBlock in the native progress template; assertions now identify LoadingMessage explicitly. Expanded divider regression exposed an older solid-brush assumption: HEAD already uses LightGlassMaterial.Rim. The test now requires that exact existing shared brush and retains the one-DIP geometry and interaction checks. No product theme paint was changed for that correction. Earlier failing runs are kept alongside the final passing authority.

## Local delivery

Default Release Prepare and Verify succeeded (`release-prepare.log`, `release-verify.log`): 0 build warnings/errors, 95 retained sample workspaces and 464 window definitions. `binary-identities.json` confirms exact Core/Application/App equality with the tested output. Localization check passed with 5,046 translations, 4,361 UI occurrences, no missing entries/errors. Source whitespace checks passed. No foreground application was opened or closed.
