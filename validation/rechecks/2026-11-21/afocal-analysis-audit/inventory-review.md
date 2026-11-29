# 80-entry unit and applicability review

Raw requested/effective diagnostic settings, axes, units, scalar metadata and outcomes are in the JSON files. The five timeouts remain in the initial record; the separately identified smaller-grid run is used below. Success here means execution with finite plotted coordinates and reviewed domain units, not external numerical accuracy.

| Analysis | Outcome | Typed axes (X / Y) | Review |
|---|---|---|---|
| Single Ray Trace | Success | Millimeter / Millimeter | Physical intersections/pupil geometry; keep length or prescribed angular units |
| Non-Sequential Ray Trace | NotApplicable | scalar/report | No NSC objects/detectors in this sequential prescription; unrelated applicability |
| Non-Sequential Detector Viewer | NotApplicable | scalar/report | No NSC objects/detectors in this sequential prescription; unrelated applicability |
| First Order | Success | scalar/report | Prescribed paraxial/report quantities; lengths and waves remain meaningful by definition |
| Seidel Coefficients | Success | scalar/report | Prescribed paraxial/report quantities; lengths and waves remain meaningful by definition |
| Seidel Diagram | Success | Dimensionless / Millimeter | Prescribed paraxial/report quantities; lengths and waves remain meaningful by definition |
| Spot Diagram | Success | Milliradian / Milliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Full Field Spot Diagram | Success | Milliradian / Milliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Matrix Spot Diagram | Success | Milliradian / Milliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Configuration Matrix Spot Diagram | Success | Milliradian / Milliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Ray Fan | Success | Dimensionless / Milliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Footprint Diagram | Success | Millimeter / Millimeter | Physical intersections/pupil geometry; keep length or prescribed angular units |
| Grid Distortion | Success | Dimensionless / Dimensionless | Object-field inverse mapping: angle-field tangents are dimensionless; concurrent geometry fix |
| Field Curvature and Distortion | Success | Diopter / Degree; Percent / Degree | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Field Curvature | Success | Diopter / Degree | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Color Focus Shift | Success | Diopter / Micrometer | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Lateral Color | Success | Milliradian / Degree | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Axial Aberration | Success | Diopter / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Full Field Aberration | Success | Degree / Degree | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only. 15 s initial limit; explicit 3-point/3×3 recheck |
| Encircled Energy | Success | Milliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Diffraction Encircled Energy | Success | Milliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Geometric Line Edge Spread | Success | Milliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Extended Source Encircled Energy | Success | Milliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Pupil Aberration | Success | Dimensionless / Percent | Physical intersections/pupil geometry; keep length or prescribed angular units |
| RMS vs Field | Success | Degree / Wave | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| RMS vs Wavelength | Success | Micrometer / Milliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| RMS vs Focus | Success | Diopter / Wave | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| RMS Field Map | Success | Degree / Degree | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only. 15 s initial limit; explicit 3-point/3×3 recheck |
| RMS Wavefront vs Field | Success | Degree / Wave | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Zernike vs Field | Success | Degree / Wave | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Through Focus | Success | Diopter / Milliradian; Milliradian / Milliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Fourier Through Focus MTF | Success | Diopter / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Huygens Through Focus MTF | Success | Diopter / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Geometric Through Focus MTF | Success | Diopter / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Fourier MTF vs Field | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only. 15 s initial limit; explicit 3-point/3×3 recheck |
| Huygens MTF vs Field | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Geometric MTF vs Field | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| FFT Surface MTF | Success | CyclesPerMilliradian / CyclesPerMilliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| FFT MTF Map | Success | Degree / Degree | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only. 15 s initial limit; explicit 3-point/3×3 recheck |
| Huygens Surface MTF | Success | CyclesPerMilliradian / CyclesPerMilliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Geometric MTF Map | Success | Degree / Degree | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only. 15 s initial limit; explicit 3-point/3×3 recheck |
| Angle vs Image Height | Success | Millimeter / Degree | Physical intersections/pupil geometry; keep length or prescribed angular units |
| Angle vs Image Height - Through Pupil | Success | Millimeter / Degree | Physical intersections/pupil geometry; keep length or prescribed angular units |
| Angle vs Image Height - Through Field | Success | Millimeter / Degree | Physical intersections/pupil geometry; keep length or prescribed angular units |
| Cardinal Points Data | Success | scalar/report | Prescribed paraxial/report quantities; lengths and waves remain meaningful by definition |
| Vignetting Diagram | Success | Degree / Dimensionless | Physical intersections/pupil geometry; keep length or prescribed angular units |
| Relative Illumination | NotApplicable | scalar/report | Existing finite-conjugate irradiance definition; not applicable |
| Incoherent Irradiance | Success | Millimeter / Millimeter | Physical intersections/pupil geometry; keep length or prescribed angular units |
| Radiant Intensity | Success | Degree / Degree; Degree / WattsPerSteradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Y-Ybar | Success | Millimeter / Millimeter | Physical intersections/pupil geometry; keep length or prescribed angular units |
| PSF | Success | Milliradian / Milliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| FFT PSF Cross Section | Success | Milliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| FFT Line Edge Spread | Success | Milliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Huygens PSF | Success | Milliradian / Milliradian | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Huygens PSF Cross Section | Success | Milliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| MTF | Success | CyclesPerMilliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Huygens MTF | Success | CyclesPerMilliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Geometric MTF | Success | CyclesPerMilliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Sampled MTF | Success | CyclesPerMilliradian / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Contrast Loss Map | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Optical Path Difference | Success | Dimensionless / Wave | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Foucault Analysis | Success | Dimensionless / Dimensionless | Angular FFT knife position plus pupil-plane output; concurrent Foucault implementation |
| Wavefront Map | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Interferogram | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Wavefront | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Centroid Sphere Wavefront | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Best Fit Sphere Wavefront | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Zernike Fringe | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Zernike Standard | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Zernike Annular | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Image Simulation | NotApplicable | scalar/report | Finite image-pixel pipeline; now explicitly not applicable in afocal space |
| Geometric Image Analysis | NotApplicable | scalar/report | Finite image-pixel pipeline; now explicitly not applicable in afocal space |
| Geometric Bitmap Image Analysis | NotApplicable | scalar/report | Finite image-pixel pipeline; now explicitly not applicable in afocal space |
| Light Source Analysis | Success | Degree / Degree; Degree / Dimensionless | Input-source distribution; does not imply angular image mapping is implemented |
| Partially Coherent Image Analysis | NotApplicable | scalar/report | Finite image-pixel pipeline; now explicitly not applicable in afocal space |
| Extended Diffraction Image Analysis | NotApplicable | scalar/report | Finite image-pixel pipeline; now explicitly not applicable in afocal space |
| Jones Pupil | Success | Dimensionless / Dimensionless | Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only |
| Prescription Report | Success | scalar/report | Prescribed paraxial/report quantities; lengths and waves remain meaningful by definition |
| System Data Report | Success | scalar/report | Prescribed paraxial/report quantities; lengths and waves remain meaningful by definition |
| Classified Data Report | Success | scalar/report | Prescribed paraxial/report quantities; lengths and waves remain meaningful by definition |
