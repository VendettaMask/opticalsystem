# Scalar Huygens PSF and the twentieth executable pure NSC example

Functional continuation, 2026-11-30. All verification is headless/background. The original prescriptions and resources are unchanged; vendor pixel-precision equivalence is not certified.

## Computation and eligibility

The rectangular detector's positive `PsfWavelengthNumber` now selects scalar Huygens PSF accumulation. Each incident ray contributes its plane-wave amplitude and geometric phase to **every detector pixel centre**, in the detector's local coordinate system. Complex contributions use compensated summation. Incoherent spatial/angular bins and the geometrical power ledger retain their established meanings.

Geometric phase is a separate typed channel, formed from the source's initial phase and cumulative optical path. It carries the actual phase wavelength and incident refractive index, including finite source coherence length. Split branches inherit the same sampled carrier. This does not invent a Jones axis or enable polarized Fresnel losses when the original trace has polarization disabled. Ordinary Jones and coherent-pixel modes retain their previous paths. Sources in different explicit coherence groups add intensities; the raw scalar fields remain separate.

The implementation follows the documented [rectangular detector PSF, geometric-phase and power-normalization conventions](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Detector_Rectangle_Object.html). PSF power is normalized separately for each group to its incident geometrical power, including a single-pixel detector. This convention is independent of the ordinary pixel-coherence normalization checkbox. Roundoff-scale cancellation is not amplified into full power; phase there remains undefined. Finite-window normalization assumes adequate angular diversity and a suitably resolved small detector. It is not an absolute diffraction-energy prediction for arbitrary truncated windows or parallel beams.

The current supported contract requires all active sources to emit the same selected central wavelength and detector polarization flag 0. Unused wavelength-editor rows are allowed; duplicate physical wavelengths resolve to the same data bin while preserving the requested editor-row metadata. Nonzero PSF polarization flags, active multi-band sources, mirroring and unknown scattering phases remain blocked. Disabled scattering data is preserved. This is a scalar plane-wave model, not a new vector diffraction solver.

Each trace/reconstruction shares the existing 100,000,000 direct-PSF work cap across detectors, counting actual wavelet×pixel contributions. State is bounded by the existing pixel/group numerical-slot budget; no unbounded ray list is retained. Row-level cancellation checks remain active. This implementation executes in managed C# on CPU.

## Native files, editing and replay

New fully executable original file: `Coherence Interference and Diffraction/Interference Example 4- Diffraction Limited Imaging.ZMX`.

Its original settings launch **1000 rays and 8000 segments**, with polarization and global ordinary coherent detection still off. Both detectors receive approximately **0.996568777377 W**. The 99×99 PSF sums to the same received power within floating-point roundoff. Source power is approximately 1 W; the remaining 0.003431223 W is material absorption. Escaped and truncated powers are zero. These are current product calculations, not an independent commercial numerical capture.

All 106 original file hashes match the previous cohort. Pure NSC runnable count increases **19 → 20 of 64**; 44 remain pending. Mixed-mode classification retains its previous scope. `import-audit.json.gz` lists every file and its remaining diagnostics.

The native detector inspector edits the PSF wavelength number with normal apply/undo. The viewer exposes coherent PSF power and raw scalar real/imaginary/magnitude/phase. Scalar mode is distinct from the legacy X/Y/Z Jones choices; phase units and undefined-pixel masks survive CSV metadata. Chinese/English/Japanese native inspector and viewer PNGs are included. Actual screenshots also exposed untranslated dynamic titles, profiles and statistics; these now use the shared catalog while names, groups and numeric arguments remain opaque.

STAROPT payload **45** preserves the optional detector setting, including disabled objects, and rejects downgrades that would discard it. STARRDB **4** explicitly declares `HasGeometricPhase`; every segment carries wrapped phase, carrier wavelength, group and refractive index. Writers/readers validate this channel, and mismatched older protocols are rejected. Without PSF, previous scalar/Jones/finite-coherence database versions 1/2/3 continue to be selected. Unrelated newer project/snapshot capabilities in the shared checkout are retained.

## Independent controls and regressions

**145 current-build scoped cases pass**, including the original 1000-ray trace and three-language inspector/power/phase workflow. The final run reuses the normal desktop product assemblies with `BuildProjectReferences=false`. Normal Release Prepare compiles with zero warnings/errors; Verify passes with 95 sequential sample workspaces and 464 window settings. Product and test copies of Core, Application and App have matching SHA-256 identities. Repeated runs below are retained as history and are not added to 145.

- Two plane waves reproduce the analytical fringe shape across all pixels, including a rotated/translated detector; only two geometrical pixels receive ray hits.
- Independent groups give a uniform intensity sum. Exact destructive cancellation leaves an undefined phase and does not normalize numerical noise into a beam.
- A uniformly sampled circular angular pupil (2821 sources) reproduces the Bessel/Airy line profile; maximum absolute normalized-profile difference is about 0.001115. This checks finite-pupil shape, not absolute two-dimensional diffraction power.
- Scalar propagation uses central-wavelength material indices and a separately sampled phase carrier. Fresnel children retain one carrier, conserve the geometrical power ledger, and replay their PSF exactly.
- Repeated physical wavelength rows select identical PSF power and preserve the selected row in phase metadata.
- Version gates, corrupt phase/carrier/medium/group metadata, work caps, cancellation and ordinary stochastic polarization without PSF are covered.
- Existing source-coherence, Jones/Stokes, scattering, lens rims, import, document, database and native viewer paths are included in the final scoped run.

The raw TRX files retain the initial UI selector failures and an invalid duplicate-wavelength test setup. The selector was corrected for localized accessibility names; the wavelength test now constructs an actual repeated physical wavelength instead of assuming the original file's second wavelength equals its first. No wavelength mismatch was silently accepted. Transient shared build-file locks/unfinished unrelated compilation are recorded in early logs; no user process was terminated and no old executable was launched.

Final test totals, original trace output, binary identities and normal Release Prepare/Verify receipts are in `summary.json`. Repeated runs are not added together. No full optical precision matrix, foreground app interaction, commit, push or packaging was performed.
