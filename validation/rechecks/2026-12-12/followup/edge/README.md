# Edge raster support follow-up

## Finding

Existing native data reveal a general detector-boundary rule in Zemax's angular Image Simulation output. The control is an afocal plane, so the measured effect is independent of lens design. The native export maps pixel centers around the raster center and changes the valid source support when pixel pitch changes. The first and last columns are not symmetrically retained at exactly unity scale: the final x column is black, while the final y row remains encoded. This is a one-sided horizontal endpoint discontinuity, separate from a global sensor-origin offset.

The input has red `4*x+3 mod 256`, green `4*y+3 mod 256`, and constant blue. Decoding the central 60% avoids boundary clipping. Across 24 pitch scales from 0.97 to 1.12, fitted x/y source-coordinate slopes follow the requested scale with a maximum slope deviation of 0.004 over the 24 scales. Byte-value quantization and interpolation leave subpixel fit residuals, so those fitted intercepts are not precise enough to estimate sensor origin. At exact unit scale, the coordinate ramp has zero fitted origin shift. The earlier apparent -0.25-pixel offset came from decoding the one-level byte-code loss as position. The coordinate data provide no support for shifting the product sensor origin.

For enlargement, the live output bounds match this centered affine support test: `-0.5 <= c + scale*(pixel-c) < N-0.5`, where `c=(N-1)/2`. At scale 1.02 the active bounds are x=6..633 and y=5..474. At 1.12 they are x=34..605 and y=26..453. At shrink scales, the support fills the output array.

## Direct endpoint test

The separate edge-column pattern marks source x=0 green and x=639 red. At scale 0.998 the last output column x=639 is green (254). At scale 1.000 it is black. At scale 1.002 the final source column's red marker appears at x=638, while x=639 is black. Meanwhile the horizontal center-column control keeps y=479 valid at all three scales. This independently localizes the endpoint behavior to the horizontal output boundary.

These are Image Simulation output exports. The centerline coordinates reveal the effective output-to-input mapping, and the endpoint marks reveal the support. They do not reveal whether the renderer internally uses a forward splat or inverse gather. An isolated subpixel impulse plus half-pixel edge ramps would be needed to distinguish those internal algorithms. Neither result licenses cropping the user's image or changing sampling.

## Evidence and reproducibility

- [24-scale pixel-coordinate fit and boundary table](scale-boundaries.csv)
- [three-scale isolated first/last-column control](edge-column-controls.csv)
- [raw 24-scale Zemax center lines](../../accuracy/lattice/native-raster.json)
- [raw 2026-12-08 edge-only controls](../../../2026-12-08/remaining-25-edge/native-raster-columns/native-raster.json)
- [native capture scripts](../../../2026-12-08/remaining-25-edge/native-raster-columns.py)

No product source was changed, and no Zemax instance was started. This establishes a native-export boundary asymmetry that can contribute to the 183/92 right-edge differences. It does not yet prove the exact share of those errors in the two complete lens images, nor supply a product change that can meet the unchanged all-pixel acceptance criterion.

