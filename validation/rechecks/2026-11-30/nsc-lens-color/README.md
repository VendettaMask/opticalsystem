# Non-sequential color temperature and independent lens rims

Functional continuation, 2026-11-30. Verification is background/headless. Original example bytes are unchanged; no vendor pixel-precision certification is claimed.

## Implemented behavior

Source color model 6 now integrates the Planck radiator against the original CIE 1931 2-degree observer over 360–830 nm, on its complete 1 nm grid with trapezoidal endpoint weights. The resulting normalized XYZ target goes through the existing declared nonnegative spectrum fit on the requested emission bands. Changing those bands does not redefine the target color. Model 7 continues to sample the actual blackbody spectrum. Invalid temperatures and infeasible color/band combinations remain blocked. Explicit fitted weights, the fit protocol and lumen-to-watt conversion survive native saving.

This distinction follows the primary [source color-model specification](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Sources.html). Approximate Planckian coordinate controls include the author's [color-temperature table](https://docs-hoffmann.de/coltemp18102003.pdf); the 10,000 K initial test constant came from a different approximation and was corrected to the directly tabulated locus, without changing the physical integration or widening its tolerance. This is an approximate color-coordinate control, not a certification of proprietary fitted spectral weights.

Rotational refractive standard lenses now retain four independent radii: front/rear clear and front/rear mechanical. Curved caps stop at their clear radii; flat annuli extend to their mechanical edges at the clear-radius sag. A straight tapered wall joins these edges. Intersection normals use the actual taper. Rendering uses the same cap, shoulder and rim dimensions. Validation rejects invalid clear radii, non-real sags, intersecting front/rear profiles and cap/side-wall crossings. Negative-clear-radius hyperhemispheres and reflective/absorbing native lens materials retain their previous import restrictions. Previously supported unequal-edge lenses without shoulders retain their existing optical-assembly mapping.

The general geometry follows the primary [standard-lens definition](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Standard_Lens.html). Exact ray locations and normals are independently checked against analytical conic sag and a straight taper. The acceleration bounds now use actual cap sag extrema, fixing missed intersections with high-sag lenses. Native editing exposes all four radii with Chinese/English/Japanese accessibility labels and atomic undo. `BackMechanicalRadius` is nullable, omitted for the legacy shared radius and requires STAROPT 43 when present. Older payloads cannot silently discard it. The existing ray-database representation needs no geometry-field extension.

## Original files and remaining restrictions

All 106 original file identities match the previous cohort. Of 64 pure NSC files, **19 remain fully executable and 45 remain pending**. No active settings were removed and isolated controls are not counted as original-file passes.

| Original file | Blocking entries before → after | Remaining boundary |
| --- | --- | --- |
| Coherence Interference and Diffraction/Interference Example 4- Diffraction Limited Imaging.ZMX | 2 → 1 | Its Huygens PSF detector mode |
| LightningTrace/Lightning Trace Demonstration 1.ZMX | 5 → 3 | Three unmapped NSCS 22 settings |
| LightningTrace/Lightning Trace Optimization Demonstration.ZMX | 11 → 9 | Three NSCS 22 settings and six global optimization records |

The two lighting files' original 6500 K source is now recovered with its seven fitted emission bands. The third lens in the imaging file retains its exact separate radii. Whole-file tracing remains blocked by the listed original settings. Their undocumented NSCS serialized positions were not inferred from zero values or silently treated as defaults.

## Verification records

**75 distinct scoped cases pass:** 68 in the final functional run and seven all-object inspector configurations from the integration run. The three subsequent native-inspector screenshot cases repeat existing cases and are not added. Normal Release preparation and Verify pass with zero build warnings/errors, preserving 95 sequential sample workspaces and 464 analysis-window settings. Product and test copies of Core, Application and App have matching SHA-256 identities.

Unrelated concurrent changes updated the shared product assemblies during finalization. The stale-source guard correctly refused a Verify attempt (`release-verify-stale.log`). After preparing the current source, the 68-case functional group was rerun as `geometry-color-current-build.trx`, and the three native-inspector cases were repeated. No old executable was launched. The unrelated newer STAROPT/snapshot capabilities were retained; this cohort's independent-radius payload still selects version 43 when no higher-version feature is present.

The binary guard also detected a shared Core output changed by a diagnostic build (`release-verify-binary-guard.log`). The final normal desktop preparation restored its complete output; the last 68-case run used `BuildProjectReferences=false` to build only the tests against those product assemblies. Final Verify and all three product/test assembly identities were then checked together.

`summary.json` records final scoped verdicts, source identities, the three reduced boundaries, normal Release receipts and product/test binary identities. `import-audit.json.gz` records all 106 files. Raw TRX files retain initial failures and final outcomes; repeated cases are not added together.

Initial geometry controls were corrected to disable Fresnel branch splitting when asserting a single geometric path through equal-index boundaries. An unrelated detector-moments assertion was replaced with actual positive spectral-band reception. The expanded regression also found a stale IES test: this family is already implemented, so its deliberately incomplete fixture must report `ObjectDefinition`, while remaining blocked, instead of the old `ObjectType` diagnostic. The incomplete source data and strict failure requirement were retained.

The headless native-property checks cover three languages and real apply/undo. Existing all-object inspector tests cover five themes, narrow windows, larger fonts, scrolling and the fixed apply area. PNGs capture the actual lens inspector with the four radius fields. No foreground app was launched, restarted or closed, and no full optical precision matrix, commit, push or packaging was performed.
