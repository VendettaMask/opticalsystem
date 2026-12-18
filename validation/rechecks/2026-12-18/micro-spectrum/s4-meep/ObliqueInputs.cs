using OpticalSystemDesign.MicroOptics;

static partial class ObliqueCheck
{
    static void WriteInputs(Case[] cases)
    {
        Directory.CreateDirectory("inputs");
        var manifest = new List<string>();
        foreach (var c in cases)
        {
            var s = c.Scene.Validate();
            var layers = s.Structures.OrderBy(o => o.Z).ToArray();
            double cursor = 0;
            foreach (var o in layers)
            {
                if (o.X != 0 || o.Y != 0 || o.Z - o.Height / 2 != cursor ||
                    o.PitchX != layers[0].PitchX || o.PitchY != layers[0].PitchY)
                    throw new InvalidDataException(c.Id);
                cursor += o.Height;
            }
            var plan = NanoSpectrumSolver.PlanMesh(s);
            if (s.Thickness != 300 || s.Margin != 120 || s.MonitorZ != 850 || s.SourceZ != 1080 ||
                plan.Step != s.MeshStep || s.MeshStep is not (10 or 20))
                throw new InvalidDataException(c.Id);
            manifest.Add($"{c.Group} {c.Id}");
            void Write(string suffix, string text) =>
                File.WriteAllText($"inputs/{c.Id}{suffix}", text.ReplaceLineEndings("\n"));

            // Map the physical periodic Y axis to S4's 1D X axis; the ridge runs along -Y.
            bool ridge = s.MaxFourierOrder == 25;
            double phi = (s.AzimuthDegrees + (s.IncidenceDegrees < 0 ? 180 : 0) + (ridge ? 270 : 360)) % 360;
            var lua = ReferenceInputs.S4(s, layers)
                .Replace("SetExcitationPlanewave({0,0}", $"SetExcitationPlanewave({{{Math.Abs(s.IncidenceDegrees)},{phi}}}")
                .Replace("local tx,rx=power(1,0)\nlocal ty,ry=power(0,1)", "local tx,rx=power(0,1)\nlocal ty,ry=power(1,0)");
            if (!lua.Contains("local tx,rx=power(0,1)") || lua.Contains("SetExcitationPlanewave({0,0}"))
                throw new InvalidDataException("Missing S4 incidence");
            Write(".lua", lua);
            foreach (string pol in new[] { "p", "s" })
                Write($"-{pol}.ctl", MeepOblique(s, layers, pol));
        }
        File.WriteAllText("inputs/cases.txt", string.Join("\n", manifest) + "\n");
    }

    static string MeepOblique(NanoScene s, NanoStructure[] layers, string pol)
    {
        // Keep the benchmark geometry, Lorentz fits and flux subtraction of the normal run.
        // Launch one Meep process per target wavelength: a fixed tangential k cannot
        // represent a fixed angle across the band. Both pulses use the same k and grid.
        string original = ReferenceInputs.Meep(s, layers, "Ex").ReplaceLineEndings("\n");
        string Prefix(string before) => original[..original.IndexOf(before, StringComparison.Ordinal)];
        string Tail(string from) => original[original.IndexOf(from, StringComparison.Ordinal)..];
        double Clean(double v) => Math.Abs(v) < 1e-14 ? 0 : v;
        var (sin, cos) = Math.SinCos(s.AzimuthDegrees * (Math.PI / 180));
        double sx = layers.All(o => o.Shape == NanoShape.Box && o.Width == o.PitchX) ? .02 : layers[0].PitchX / 1000;
        double sy = layers.All(o => o.Shape == NanoShape.Box && o.Length == o.PitchY) ? .02 : layers[0].PitchY / 1000;
        double width = Math.Abs(s.IncidenceDegrees) >= 55 ? 4.5 : 1.6;
        double z = s.MeshStep == 10 ? .76 : .79;
        string Source(string component, double a) => Clean(a) == 0 ? "" : $$"""
              (make source (src (make gaussian-src (frequency f0) (width {{width}}) (cutoff 6)))
                (component {{component}}) (amplitude {{a:R}}) (amp-func phase-at)
                (center 0 0 {{z}}) (size {{sx}} {{sy}} 0))
            """;
        string setup = $$"""
            (define-param nm 600)
            (define f0 (/ 1000.0 nm))
            (set! k-point (vector3 (* f0 {{Clean(s.Incident.X):R}}) (* f0 {{Clean(s.Incident.Y):R}}) 0))
            (define (phase-at r) (exp (* 0+1i 6.283185307179586 (vector3-dot k-point r))))
            """ + "\n";
        string sources = $$"""
            (set! sources (list
            {{Source("Ex", pol == "p" ? cos : -sin)}}
            {{Source("Ey", pol == "p" ? sin : cos)}}
            ))
            (define wavelengths (list nm))
            """ + "\n";
        var text = Prefix("(set! k-point") + setup +
            Prefix("(set! sources")[original.IndexOf("(set! eps-averaging?", StringComparison.Ordinal)..] +
            sources + Tail("(define (port z)");
        int check = text.IndexOf("(for-each (lambda (a b)", StringComparison.Ordinal);
        text = text[..check] + text[text.IndexOf("(for-each (lambda (nm f)", StringComparison.Ordinal)..];
        return text.Replace("(run-until 14)", $"(run-until {12 * width + 16:R})")
            .Replace("(run-until " + (.299792458 * s.TimeWindowFs + 8 * (s.MeshStep == 10 ? 1.50 : 1.54)).ToString("R") + ")",
                $"(run-until {.299792458 * s.TimeWindowFs + 8 * (s.MeshStep == 10 ? 1.50 : 1.54) + 6 * (width - .5):R})")
            .Replace("(if (or (>= a 0) (>= b 0)) (error \"invalid incident flux\"))", "")
            .Replace("(display (- (/ (power r) a))) (newline)", "(display (- (/ (power r) a))) (display \",\") (display a) (display \",\") (display b) (newline)");
    }
}
