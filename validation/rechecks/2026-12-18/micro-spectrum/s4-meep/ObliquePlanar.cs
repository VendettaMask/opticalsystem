using OpticalSystemDesign.MicroOptics;

static partial class ObliqueCheck
{
    // For an X-invariant ridge with kx=0, Maxwell separates exactly into two
    // two-dimensional problems. Rotate physical Y,Z,X onto Meep X,Y,Z.
    static void WritePlanar(IEnumerable<Case> cases)
    {
        Directory.CreateDirectory("inputs");
        var manifest = new List<string>();
        foreach (var c in cases.Where(c => c.Scene.MaxFourierOrder == 25 &&
            c.Scene.IncidenceDegrees == 30 && c.Scene.AzimuthDegrees == 90 &&
            (c.Scene.MeshStep == 10 || c.Scene.TimeWindowFs == 200)))
        {
            var s = c.Scene;
            var layers = s.Structures.OrderBy(o => o.Z).ToArray();
            bool fine = s.MeshStep == 10;
            string pitch = (layers[0].PitchY / 1000).ToString("R");
            string group = !fine ? "coarse" : s.TimeWindowFs == 200 ? "plane" : "deep";
            string id = c.Id + "-yz";
            manifest.Add($"{group} {id}");
            foreach (string pol in new[] { "p","s" })
            {
                var text = MeepOblique(s, layers, pol)
                    .Replace("dimensions 3", "dimensions 2")
                    .Replace($"(size 0.02 {pitch} ", $"(size {pitch} ")
                    .Replace(fine ? "2.08)))" : "2.54)))", fine ? "2.08 no-size)))" : "2.54 no-size)))")
                    .Replace("vector3 (* f0 0) (* f0 0.49999999999999994) 0", "vector3 (* f0 0.5) 0 0")
                    .Replace("direction Z", "direction Y")
                    .Replace("(component Ex)", "(component Ez)").Replace("(component Ey)", "(component Ex)")
                    .Replace("(center 0 0 ", "(center 0 ").Replace("(center -1e-9 -1e-9 ", "(center -1e-9 ")
                    .Replace("(size infinity infinity 0.3)", "(size infinity 0.3 infinity)")
                    .Replace("(port 0.53)", "(port 0.5325)").Replace("(port 0.57)", "(port 0.575)");
                foreach (var layer in layers)
                    text = text.Replace($"(size infinity {layer.Length/1000} {layer.Height/1000})",
                        $"(size {layer.Length/1000} {layer.Height/1000} infinity)");
                if (!text.Contains("vector3 (* f0 0.5) 0 0") || !text.Contains("no-size") ||
                    !text.Contains(pol == "p" ? "(component Ex)" : "(component Ez)")) throw new InvalidDataException(id);
                File.WriteAllText($"inputs/{id}-{pol}.ctl", text);
            }
        }
        File.WriteAllText("inputs/planar.txt", string.Join("\n",manifest) + "\n");
    }
}
