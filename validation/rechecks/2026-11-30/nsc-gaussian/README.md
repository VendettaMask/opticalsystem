# Gaussian scattering parameters and fixed-direction source counts

Scope: functional non-sequential continuation on 2026-11-30. No interactive desktop operation or new vendor pixel-precision certification.

## Product changes

- `SourceRay` retains native layout/analysis counts through Core, DTOs, editor apply, undo and native save/reopen. Shared launch/count paths use those counts and divide source power by the count. Default native sources remain one ray; explicit `DirectRay` remains one ray. Saved source counts can reach the existing 10-million scene budget; temporary overrides retain their one-million cap.
- Pure NSC POB built-in Gaussian face settings and rectangle `Gaussian_XY.DLL` settings map to immutable typed data. Original global scattering state, mesh face identities and ideal coatings persist. There is no DLL execution or sample-name routing.
- The scalar Gaussian direction sampler draws independent Gaussian tangent projections about the projected specular ray and rejects points outside the outgoing unit disk. Widths are dimensionless direction cosines. XY axes follow the local plane of incidence, with a local-axis convention at normal incidence. Both zero widths return the specular direction directly; an active single-zero-width distribution remains unsupported, while its inactive data can persist. No arbitrary rejection cap or biased fallback is used; pause/cancellation checks remain available. Grazing and rotated-frame controls cover the hemisphere and reference-axis boundaries.
- Active transport is limited to nonpolarized, incoherent rectangular mirrors with full scatter fraction and one scatter ray. Survival power is accounted as reflection plus absorption. Zero fraction and globally disabled scattering retain specular behavior. Refractive, polarized/coherent, partial-fraction and multiple-scatter-ray execution remains explicitly unsupported.
- STAROPT v41 is selected for these fields or saved source counts above the former per-source limit; downgrade rejection is tested. Mesh geometry is checked again after archive attachment. All earlier features retain their required versions.

## Original built-in files

The same 106 source hashes were checked against the preceding filament audit. The only executability transition is `Ray splitting/Beam splitter.ZMX`: pure NSC runnable **17 → 18** out of 64; pending **47 → 46**. The 42 mixed files keep their earlier classification/evidence. See `import-audit.json.gz` and `summary.json`.

The original beam splitter uses one source ray, polarized splitting and **surface scattering OFF**. Its four Gaussian face settings are retained rather than discarded. Workspace import, layout, rename/undo, ray-database analysis and native save/reopen preserve the settings and reproduce detector arrays. Its small original branch cutoff remains part of the saved settings and is reported as truncated power; it is not silently removed.

`Scattering/Mixed Lambertian Gaussian Specular Scattering.ZMX` still has a zero source-direction vector. The named model in its records is Gaussian_XY, with its actual first-three-parameter meaning; unused slots are preserved rather than reinterpreted from the filename. The source-direction blocker remains. Arbitrary model names/records remain blockers.

## Isolated external control

The public [Gaussian_XY documentation and sample](https://optics.ansys.com/hc/en-us/articles/43071132076435-How-to-create-a-user-defined-scattering-function) supply an independent direction-model control. The downloaded original remains unchanged and **does not fully import**: it contains three unrelated unsupported `NSCS 4 0 0` settings. A separate control file excludes those three records explicitly, retaining the source, geometry and Gaussian parameters. This is an isolated model test, not an unmodified official-sample pass or a new built-in example.

That isolated control completes 10,000,000 source rays and 19,999,763 segments; the detector receives about 0.9999763 W, escaped power is 0.0000237 W and truncated power is zero. Detector arrays are identical after native save/reopen at 4096 rays. Original and derived hashes and excluded records are retained in `official-control.json`. No native DLL was downloaded into product assets or executed.

Gaussian distribution, source counts and coordinate semantics were checked against primary documentation: [surface models](https://optics.ansys.com/hc/en-us/articles/42661773980563-What-scattering-models-are-available-in-OpticStudio), [fixed-direction source](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Source_Ray.html), and [common source parameters](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Parameters_Common_to_All_Source_Objects.html). Distribution moments/CDF, oblique anisotropy, hemisphere, unit length, power, switch behavior and persistence are functional mathematical checks, not independent commercial pixel parity.

## Verification

109 distinct scoped tests passed: the 69-test regression run, 56-test document/integration/archive run and final 19-test boundary run overlap. Final scoped results, build receipts and product/test assembly identities are recorded in `summary.json`. The initial test wrongly required zero truncated power for the original splitter; the original cutoff does truncate low-power branches. The corrected test retains the original cutoff and checks the complete power accounting. No optical input was changed to force a pass. A Release preparation detected concurrent source edits and correctly refused its stale receipt; the failed preparation log is retained separately from the final receipt.
