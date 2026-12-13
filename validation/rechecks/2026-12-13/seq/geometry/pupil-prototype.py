from pathlib import Path
d=Path(__file__).resolve().parent/'obj'/'pupil'
d.mkdir(exist_ok=True,parents=True)
root=d.parents[6]
f=root/'src/OpticalSystemDesign.Core/Services/Paraxial.cs'
text=f.read_text(encoding='utf-8-sig')
previous="""        return 2 * (imageHeight + (imageSlope * EstimateExitPupilLocation(wavelengthMicrometers)));"""
revision="""        var pupilDistance = EstimateExitPupilLocation(wavelengthMicrometers, out var atInfinity);
        var shift = imageSlope * pupilDistance;
        var radius = imageHeight + shift;
        // When projection back to the pupil cancels at least half the
        // significant bits, evaluate the identical transverse magnification
        // using the known determinant of the stop-to-image transfer instead.
        var scale = Math.Abs(imageHeight) + Math.Abs(shift);
        if (!atInfinity && !HasGradientIndex && double.IsFinite(scale)
            && Math.Abs(radius) < Math.ScaleB(scale, -26))
        {
            var surfaces = _optic.SurfaceGroup.Items;
            var stop = surfaces.ToList().FindIndex(s => s.IsStop);
            if (stop > 0 && stop < surfaces.Count - 1)
            {
                // At z = -B/D the stop slope drops out of y + z*u.
                // Use the signed index ratio rather than A*D - B*C.
                var m = TraceMatrix(stop, surfaces.Count, wavelengthMicrometers * 1000,
                    out var determinant, includeTrailingTranslation: false);
                var z = -m.B / m.D;
                if (double.IsFinite(z) && double.IsFinite(m.D)
                    && Math.Abs(z - pupilDistance) <= Math.ScaleB(Math.Abs(pupilDistance), -44))
                {
                    var stable = 2 * marginal.Heights[stop][0] * determinant / m.D;
                    if (double.IsFinite(stable)) return stable;
                }
            }
        }
        return 2 * radius;"""
assert text.count(previous)+text.count(revision)==1
(d/'Paraxial.cs').write_text(text.replace(previous,revision),encoding='utf-8')
(d/'swap.targets').write_text('<Project><ItemGroup><Compile Remove="Services/Paraxial.cs"/><Compile Include="'+str(d/'Paraxial.cs')+'"/></ItemGroup></Project>')
