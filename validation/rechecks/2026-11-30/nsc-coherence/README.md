# Source coherence length and non-sequential continuation

Functional scope, 2026-11-30. All verification is background/headless. No new vendor pixel-precision certification or foreground interaction.

## General implementation

Source physics retains `CoherenceLengthMillimeters`. Zero preserves the previous monochromatic phase. A positive length L gives a uniformly drawn phase wavelength with full bandwidth lambda²/L. The central wavelength continues to drive geometry, material dispersion, extinction, coating calculations and detector wavelength bins. The phase wavelength drives propagation phase, retardance phase and the detector's pixel-centre correction. It is sampled once per launched ray and inherited across split branches.

Coherence draws have a separate deterministic stream keyed by seed and source order. They consume neither geometric random numbers nor Sobol emission dimensions. Selecting one source retains its phase realization from the complete-scene trace. Nonzero length must exceed half the largest actually emitted central wavelength, so the uniform interval remains positive. No negative-wavelength clipping or fallback is used. Zero-weight and unused spectral metadata do not create phase groups or invalidate otherwise valid bandwidths.

Pure NSC imports explicitly place the file's sources in one common coherence group. Native new sources remain independent unless users declare a group. Different nominal wavelength bins remain separate; this does not claim commercial cross-wavelength coherence equivalence. Existing saved groups are preserved; reimport or explicit editing is needed to change old imported projects.

STAROPT v42 is selected for nonzero coherence length. STARRDB v3 stores the optional phase wavelength with each normalized incident Jones state. Existing scalar v1 and monochromatic-field v2 remain readable and are still written when applicable. Writer/reader reject phase wavelengths disguised as older payloads. Full detector reconstruction reproduces the original arrays.

The source field is editable under the existing polarization/coherence group, with Chinese/English/Japanese labels, native apply and undo. Source-Ray imports also support non-mm pose and coherence-length conversion, since their other native parameters are dimensionless.

## Original example

Added runnable built-in file: `Coherence Interference and Diffraction/Interference Example 3- Coherence Length Reduces Fringe Visibility.ZMX`.

The unchanged original settings launch 100,000 rays and produce 300,000 segments. All three detectors receive 2 W within summation roundoff. The absorbing detector closes the 2 W source ledger; escaped/truncated power is zero. An additional explicitly enabled coherent-detection run uses the same original ray count and geometry. The three coherent powers are approximately 1.07260, 0.586089 and 0.519726 W; these follow the current ray-detector normalization convention, not a new optical-power ledger or independently captured pixel reference.

The 106 original source identities remain unchanged. Pure NSC runnable files increase from 18 to 19 of 64; 45 remain pending. The 42 mixed-mode classifications retain their prior scope. `summary.json` and `import-audit.json.gz` contain the final counts, source identities, trace outputs, build receipts and binary identities.

## Independent controls

- Uniform phase-wavelength range, mean and variance; analytical narrow-band sinc coherence envelope at short, 3/4-coherence and coherence-length distances.
- Identical nominal wavelengths, intersections and outgoing directions when finite coherence is switched on; interface power unchanged within floating-point roundoff.
- Oblique detector pixel-centre phase using the actual stored phase wavelength.
- One phase realization across split branches and stable per-source selection.
- Explicit common imported group produces destructive interference for opposite initial phases; local source independence remains covered by the prior tests.
- Positive-carrier limits, zero-weight/unused spectral bands, physical wavelength/group budgets and zero-length legacy behavior.
- Native units, editing/undo, STAROPT downgrade rejection, STARRDB v3 replay and refusal to discard phase data into v2.

The physical definition follows primary documentation: [coherence length modeling](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Coherence_Length_Modeling.html), [source properties](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Sources.html), and [detector phase/normalization](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Detector_Rectangle_Object.html).

## Additional UI defects found during regression

The expanded checks exposed a regex timeout while replacing already-known localization placeholders, and missed labels inside the coating dock's visual presenters. Replacement plans are now parsed once from shipped templates; captured user values remain opaque and retain literal braces and formatting. Tree localization covers both logical and visual descendants, retaining the existing binding/data protection.

The broad language test was also corrected to recognize exact document names and numbered object-choice names as opaque data; it still asserts that those names remain unchanged. This does not exempt arbitrary untranslated UI labels. Initial failure records and final scoped outcomes are retained alongside this report.

## Final verification

133 distinct scoped cases have final passing verdicts. The original 55-test physics group passed. The initial 75-test integration group exposed two UI failures; the later 46-test language/editor group passed after repair. The last 21-test group verifies the current build, all packaged file openings, source geometry/spectral/Sobol sampling preservation and the new fields. Counts overlap and are not added together. `test-results.json` preserves per-run verdicts, including the initial failures.

Normal Release preparation compiled with zero warnings/errors; the standard Verify entry passed and retained 95 sequential workspaces with 464 window settings. Product and test copies of Core, Application and App have identical SHA-256 identities. See `release-prepare.log`, `release-verify.log` and `summary.json`. No commit, push, packaging, foreground launch or full optical precision matrix was performed.
