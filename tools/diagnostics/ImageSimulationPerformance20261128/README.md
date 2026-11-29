# Image simulation performance probe

Read-only timings and call-stack sampling for the normal Core/Application image pipeline. This tool references the default Release product binaries and never invokes an external optical engine.

Pass repository root, output directory and mode (`no-ri`, `full`, `rename`, `stacks`, `full-stacks`, `comparison`, `phase`, `axis`, `grid`, `basis`). Optional arguments are timeout seconds (default 45), source-name filter, and logical processors (default 2). The output directory must contain the saved Image Simulation settings dictionary as `selected-settings.json`. Run modes sequentially at low priority; do not rebuild an output while another probe process is using it.

`comparison` fixes both sides to 32×24, one wavelength and 8×8 pupil sampling while retaining the other saved settings. `phase` checks 9×9 Huygens matrices at a declared off-axis field. These are explicit diagnostic settings and do not change product defaults. `full` preserves every saved setting. Use `-p:CoreAssemblyPath=<absolute DLL path>` to build against a specific product Core. See the [completed fix](../../../validation/rechecks/2026-11-28/image-simulation-phase-performance/README.md) for final scope and raw results.

The stack mode samples every 10,000 cancellation checkpoints. Its sample counts are not CPU-time percentages. Rename controls change the optical system display name, not a source prescription. See the [diagnostic record](../../../validation/rechecks/2026-11-28/image-simulation-performance/README.md) for settings, measured scope and the unresolved performance issue.
