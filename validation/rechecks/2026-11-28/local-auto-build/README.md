# Source-aware Windows launch — 2026-11-28

Double-clicking `D:/Projects/opticalsystem/Run-OpticalSystemDesign.cmd` now uses one preparation path with the desktop/Start Menu entries. It fingerprints the App and its 10 referenced product projects, their source/resource files, linked external resources and ancestor build metadata. Actual content and paths detect edits, new/deleted/renamed files and preserved-timestamp changes. Generated `bin/obj` files and unrelated reports do not cause compilation.

Changed inputs, missing/mixed output or an interrupted previous build trigger the normal Release build. Dependency changes request locked restore. The receipt is replaced only after success, complete output/sample validation and a second source check. Build failure or source changes during construction prevent launch. A file lock serializes launcher operations. A running application that locks the output is reported for the user to save and close; it is never killed.

`-Action Prepare` executes that same preparation without a GUI. `-Action Verify` and `.cmd --check` are read-only; they report a stale build rather than compiling. Explicit `-Action Build` remains available. Neither preparation nor launch searches for an older checkout or installed fallback.

## Verification

- [14 source/control checks](local-desktop-inputs.tests.ps1.log) passed under Windows PowerShell 5.1: unchanged sources, edits with identical size/time, references, new/deleted/renamed files, recursive external resources, dependency/build metadata, generated-output exclusion, interrupted builds, failed builds and concurrent mutation.
- [8 output-guard checks](local-desktop.tests.ps1.log) passed, including rejection of absent/wrong-source receipts and modified/missing/mixed runtime payloads.
- Actual preparation automatically built changed sources successfully; the first migration of an old receipt initialized its source fingerprint. Later preparation also detected another conversation's actual source update and rebuilt. These earlier logs retain their original pre-consolidation checkout identity.
- The final canonical-directory build completed with 0 warnings/errors. [Final unchanged preparation](canonical-unchanged.json) reported `Rebuilt: false`, with 95 sample profiles and 464 recorded windows. No application GUI was opened.

Source hashing was moved into a small local C# helper to avoid thousands of PowerShell command invocations. The real 5,047-file / 10-project input set produced the same SHA-256 before and after this internal change; observed scanning fell from about 17 seconds to about 1 second. This is local-launch bookkeeping, not an optical algorithm or product performance claim.

See [consolidation and final identity](../source-consolidation/README.md). Historical logs under this directory precede or follow that recorded migration; their original paths are not active launch configuration.
