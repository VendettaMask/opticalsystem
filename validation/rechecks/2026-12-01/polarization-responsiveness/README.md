# Polarization responsiveness and toolbar sizing — 2026-12-01

## Cause and change

The desktop runtime log showed polarization computation completing in 19–95 ms, followed by 15.8–16.9 seconds of UI presentation per pupil window. The same delay reproduced in UiLocalization.AnalysisReport: the 197-row reports took 16,939/15,739 ms. Ambiguous multi-placeholder catalog patterns repeatedly backtracked on numeric rows, blocking the UI thread before its delayed progress timer could paint.

Generated template patterns contain escaped literals and separate lazy capture groups. They now reject candidates missing a required literal, use the existing regex engine's non-backtracking mode and construct each matcher lazily after the literal checks. This preserves alias priority, repeated-placeholder equality, opaque capture values, line-ending support and the timeout/length guards; lazy construction avoids compiling every pattern at catalog startup. See Microsoft's [non-backtracking contract](https://learn.microsoft.com/en-us/dotnet/standard/base-types/regular-expression-options#nonbacktracking-mode). No ray tracer, polarization equation, sampling, optical prescription or drawing geometry was changed.

The View dropdown also uses the same 32-DIP height and 8×3 padding as Settings, with a 16×16 cube matching the adjacent icon canvas. Its dropdown arrow retains its natural width. Both 3D Layout and Solid Model use the shared builder.

## Results

`final.trx` / `final.log`: **66 passed, 0 failed, 0 skipped**, in the normal Release output. Includes first-result and automatic-start progress, cancellation and no-restart checks, all five polarization window families/themes, native ordinary/extraordinary branch reference values, view-menu height/padding/icon assertions, template near-match performance, opaque/repeated/multiline placeholders, report localization, search and loading feedback.

The final same-report timings were approximately **133 ms on first use / 8 ms warm**, with catalog initialization recorded separately. The paired saved crystal-window regression dropped from 37.28 seconds (`automatic-before.trx`) to 0.91 seconds (`targeted.trx`). Timings depend on the machine and warm state; this is a scoped display-performance result, not a numerical precision certificate. Original input/configuration/settings and trace results are retained in the timing JSON and existing native-reference regression.

`desktop-analysis-timing.log` retains only the relevant analysis timing lines. `before/first-run.png` confirms the existing empty-result progress card can display when the UI thread is available; `final/first-run.png` and `view-menu/` are current off-screen Skia captures. First-run callbacks and normal automatic parameter handling were both exercised. No foreground application was closed or controlled, and no full optical precision matrix was run.

## Default Release delivery

Prepare and read-only Verify succeeded in the normal output (`release-prepare.log`, `release-verify.log`): 0 build warnings/errors, 95 sample workspaces, 464 window definitions. Core/Application/App hashes exactly match the tested binaries (`binary-identities.json`). Localization check passed: 5,046 translations / 4,361 UI occurrences, no missing entries/errors. Source whitespace checks passed. The foreground program was not opened or closed during this repair.
