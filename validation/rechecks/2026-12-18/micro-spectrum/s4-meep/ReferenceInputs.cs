using System.Text;
using OpticalSystemDesign.MicroOptics;

// Isolated benchmark for the nine example prescriptions. No user projects are read.
static class ReferenceInputs
{
    public static readonly int[] Wavelengths = [450, 500, 550, 600, 650, 700, 750];

    public static bool Symmetric(NanoScene s) =>
        s.Structures.All(o => o.PitchX == o.PitchY && o.SizeX == o.SizeY);

    public static void Write(MicroOpticsExamples.Model model)
    {
        var s = model.Scene.Validate();
        var layers = s.Structures.OrderBy(o => o.Z).ToArray();
        double z = 0;
        foreach (var o in layers)
        {
            if (o.X != 0 || o.Y != 0 || o.Z - o.Height / 2 != z ||
                o.PitchX != layers[0].PitchX || o.PitchY != layers[0].PitchY)
                throw new InvalidDataException($"Unsupported layer in {model.Id}");
            z += o.Height;
        }
        if (s.MeshStep != 20 || s.SourceZ != 1080 || s.MonitorZ != 850 ||
            s.Margin != 120 || s.Thickness != 300 ||
            layers.Any(o => o.PitchX % 20 != 0 || o.PitchY % 20 != 0))
            throw new InvalidDataException($"Check reference grid for {model.Id}");
        Directory.CreateDirectory("inputs");
        void Save(string file, string data) =>
            File.WriteAllText($"inputs/{model.Id}{file}", data.ReplaceLineEndings("\n"));
        Save(".lua", S4(s, layers));
        if (layers.Length > 0 && layers.All(o => o.Shape == NanoShape.Box &&
            o.Width == o.PitchX && o.Length < o.PitchY))
        {
            Save("-matched.lua", S4(s, layers, stripCell: true));
            Save("-n25.lua", S4(s, layers, order: 25));
        }
        Save("-x.ctl", Meep(s, layers, "Ex"));
        if (model.Id is "pillars" or "disks")
            Save("-fine-x.ctl", Meep(s with { MeshStep = 10 }, layers, "Ex"));
        if (!Symmetric(s)) Save("-y.ctl", Meep(s, layers, "Ey"));
    }

    internal static string S4(NanoScene s, NanoStructure[] layers, bool stripCell = false, int? order = null)
    {
        bool ridge = layers.All(o => o.Shape == NanoShape.Box && o.Width == o.PitchX);
        bool film = ridge && layers.All(o => o.Length == o.PitchY);
        int side = 2 * (order ?? s.FourierOrder) + 1;
        int orders = film ? 1 : ridge ? side : side * side;
        var b = new StringBuilder();
        // Set the permittivities from optical constants, never from an output spectrum.
        var materials = layers.Select(o => o.Material).Append(s.BaseMaterial).Distinct().ToArray();
        b.AppendLine("local eps = {");
        for (int nm = 450; nm <= 750; nm++)
        {
            b.Append($"[{nm}]={{");
            foreach (var m in materials)
            {
                var e = NanoOpticalConstants.Permittivity(m, nm);
                b.Append($"{m}={{{e.Real:R},{e.Imaginary:R}}},");
            }
            b.AppendLine("},");
        }
        b.AppendLine("}");
        b.AppendLine("for nm=450,750 do");
        b.AppendLine("local S=S4.NewSimulation()");
        if (film) b.AppendLine("S:SetLattice({0.3,0},{0,0.3})");
        // The first transverse reciprocal vector (1/0.04) lies above 5/0.32.
        // S4's default circular selection therefore keeps only -5..5 along the pitch.
        else if (stripCell) b.AppendLine($"S:SetLattice({{{layers[0].PitchY / 1000},0}},{{0,0.04}})");
        else if (ridge) b.AppendLine($"S:SetLattice({layers[0].PitchY / 1000})");
        else
        {
            b.AppendLine($"S:SetLattice({{{layers[0].PitchX / 1000},0}},{{0,{layers[0].PitchY / 1000}}})");
            b.AppendLine("S:SetLatticeTruncation('Parallelogramic')");
        }
        b.AppendLine($"S:SetNumG({orders})");
        b.AppendLine("S:AddMaterial('air',{1,0})");
        foreach (var m in materials) b.AppendLine($"S:AddMaterial('{m}',eps[nm].{m})");
        b.AppendLine("S:AddLayer('top',0,'air')");
        for (int i = layers.Length - 1; i >= 0; i--)
        {
            var o = layers[i];
            b.AppendLine($"S:AddLayer('L{i}',{o.Height / 1000},'{(film ? o.Material.ToString() : "air")}')");
            if (film) continue;
            if (ridge) // S4's 1-D periodic axis is x. Swap the polarizations back in the output.
                b.AppendLine($"S:SetLayerPatternRectangle('L{i}','{o.Material}',{{0,0}},0,{{{o.Length / 2000},{(stripCell ? "0.02" : "0.5")}}})");
            else if (o.Shape == NanoShape.Cylinder)
                b.AppendLine($"S:SetLayerPatternCircle('L{i}','{o.Material}',{{0,0}},{o.Radius / 1000})");
            else b.AppendLine($"S:SetLayerPatternRectangle('L{i}','{o.Material}',{{0,0}},0,{{{o.Width / 2000},{o.Length / 2000}}})");
        }
        b.AppendLine($"S:AddLayer('base',{s.Thickness / 1000},'{s.BaseMaterial}')");
        b.AppendLine("S:AddLayer('bottom',0,'air')");
        b.AppendLine("S:SetFrequency(1000/nm)");
        b.AppendLine("""
            local function power(s,p)
              S:SetExcitationPlanewave({0,0},{s,0},{p,0})
              local inc,back=S:GetPowerFlux('top',0)
              local out=S:GetPowerFlux('bottom',0)
              return out/inc,-back/inc
            end
            """);
        b.AppendLine(ridge ? "local tx,rx=power(1,0)\nlocal ty,ry=power(0,1)"
                           : "local tx,rx=power(0,1)\nlocal ty,ry=power(1,0)");
        b.AppendLine($"assert(S:GetNumG()=={orders},'unexpected basis size')");
        b.AppendLine("io.write(string.format('%d,%.17g,%.17g,%.17g,%.17g\\n',nm,tx,rx,ty,ry))");
        b.AppendLine("end");
        return b.ToString();
    }

    // Oscillator parameters in the same order and units as NanoFdtd.Fits.
    static (double Strength, double Resonance, double Damping)[] Poles(NanoMaterial m) => m switch
    {
        NanoMaterial.Titania => [(3.69230801,193.623092,0),(.467640134,325.117646,1.26946679e-5)],
        NanoMaterial.Silica => [(1.09759195,94.6391501,0)],
        NanoMaterial.Silicon => [(8.76635399,285.496781,0),(1.93327988,376.286245,.0469500477)],
        NanoMaterial.SiliconNitride => [(3.00754719,138.469381,0)],
        _ => throw new ArgumentOutOfRangeException(nameof(m))
    };

    internal static string Meep(NanoScene s, NanoStructure[] layers, string component)
    {
        bool ux = layers.All(o => o.Shape == NanoShape.Box && o.Width == o.PitchX);
        bool uy = layers.All(o => o.Shape == NanoShape.Box && o.Length == o.PitchY);
        double sx = ux ? .02 : layers[0].PitchX / 1000;
        double sy = uy ? .02 : layers[0].PitchY / 1000;
        // Match the two supported Yee grids. z is in micrometres, offset by half
        // a cell for tangential E. Shift the back port 1/4 cell within air to
        // avoid the degenerate empty-cell monitor found in the initial run.
        bool fine = s.MeshStep == 10;
        double center = fine ? .315 : .28;
        double back = fine ? -.7375 : -.745;
        double courant = fine ? .85 / Math.Sqrt(3.25) : .4;
        var b = new StringBuilder();
        b.AppendLine($$"""
            (set! dimensions 3)
            (set! geometry-lattice (make lattice (size {{sx}} {{sy}} {{(fine ? 2.08 : 2.54)}})))
            (set! resolution {{(fine ? 100 : 50)}})
            (set! Courant {{courant:R}})
            (set! k-point (vector3 0 0 0))
            (set! eps-averaging? false)
            (set! pml-layers (list (make pml (direction Z) (thickness {{(fine ? .16 : .32)}}))))
            (set! sources (list (make source (src (make gaussian-src
              (frequency (/ 1.0 0.5625)) (width 0.5) (cutoff 6)))
              (component {{component}}) (center 0 0 {{(fine ? .76 : .79)}}) (size {{sx}} {{sy}} 0))))
            (define wavelengths '({{string.Join(" ", Wavelengths)}}))
            (define (port z)
              (map (lambda (nm) (add-flux (/ 1000.0 nm) 0 1
                (make flux-region (center 0 0 z) (size {{sx}} {{sy}} 0) (direction Z)))) wavelengths))
            (define (power f) (car (get-fluxes f)))
            (define (label nm) (string-append "air-" (number->string nm)))
            (define front-air (port {{(fine ? .53 : .57)}}))
            (define back-air (port {{back}}))
            (run-until 14)
            (define input-front (map power front-air))
            (define input-back (map power back-air))
            (display "empty-front ") (display input-front) (newline)
            (display "empty-back ") (display input-back) (newline)
            (for-each (lambda (a b)
              (if (not (and (< a 0) (< b 0) (< (abs (- (/ a b) 1)) 0.02)))
                  (error "inconsistent empty-cell flux"))) input-front input-back)
            (for-each (lambda (nm f) (save-flux (label nm) f)) wavelengths front-air)
            (reset-meep)
            """);
        foreach (var m in layers.Select(o => o.Material).Append(s.BaseMaterial).Distinct())
        {
            b.AppendLine($"(define mat-{m} (make medium (epsilon 1) (E-susceptibilities");
            foreach (var pole in Poles(m))
            {
                double f = 1000 / pole.Resonance;
                b.AppendLine($"  (make lorentzian-susceptibility (frequency {f:R}) (gamma {f * pole.Damping:R}) (sigma {pole.Strength:R}))");
            }
            b.AppendLine(")))");
        }
        b.AppendLine("(set! geometry (list");
        b.AppendLine($"  (make block (material mat-{s.BaseMaterial}) (center 0 0 {(fine ? -.464999999 : -.429999999)}) (size infinity infinity 0.3))");
        foreach (var o in layers)
        {
            double z = o.Z / 1000 - center + 1e-9;
            if (o.Shape == NanoShape.Cylinder)
                b.AppendLine($"  (make cylinder (material mat-{o.Material}) (center 0 0 {z:R}) (radius {o.Radius / 1000 + 1e-9:R}) (height {o.Height / 1000}))");
            else
            {
                string w = ux ? "infinity" : (o.Width / 1000).ToString("R");
                string l = uy ? "infinity" : (o.Length / 1000).ToString("R");
                b.AppendLine($"  (make block (material mat-{o.Material}) (center -1e-9 -1e-9 {z:R}) (size {w} {l} {o.Height / 1000}))");
            }
        }
        b.AppendLine($$"""
            ))
            (define front-sample (port {{(fine ? .53 : .57)}}))
            (define back-sample (port {{back}}))
            (for-each (lambda (nm f) (load-minus-flux (label nm) f)) wavelengths front-sample)
            (run-until {{.299792458 * s.TimeWindowFs + 8 * (fine ? 1.50 : 1.54):R}})
            (for-each (lambda (nm a b r t)
              (if (or (>= a 0) (>= b 0)) (error "invalid incident flux"))
              (display "wave,") (display nm)
              (display ",") (display (/ (power t) b))
              (display ",") (display (- (/ (power r) a))) (newline))
              wavelengths input-front input-back front-sample back-sample)
            """);
        return b.ToString();
    }
}
