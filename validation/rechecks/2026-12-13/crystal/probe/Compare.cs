using System.Text.Json;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.NonSequential;
internal static class Compare
{
 public static void Run()
 {
    var registry = new MaterialRegistry();
    var results = new List<object>();
    foreach (var file in Directory.GetFiles(".", "*-rays.json").Order())
    {
        var key = Path.GetFileName(file).Replace("-rays.json","");
        if (key is "fringes" or "inter1" or "inter3") continue;
        var prism = key.StartsWith("prism") || key.StartsWith("joint");
        var cube = key=="cube";
        using var trace = JsonDocument.Parse(File.ReadAllBytes(file));
        var records = new List<object>();
        foreach (var row in trace.RootElement.GetProperty("rays").EnumerateArray())
        {
            var wave = row.GetProperty("ray").GetProperty("wlUM").GetDouble()*1e3;
            var segments=row.GetProperty("segments").EnumerateArray().ToArray();
            CrystalMedium Crystal(string material, Vector3D axis) => new(
                registry.Resolve("BIREFRINGENT:"+material).RefractiveIndex(wave),
                registry.Resolve("BIREFRINGENT:"+material+"-E").RefractiveIndex(wave),axis/axis.Length);
            var air=CrystalMedium.Isotropic(1);
            var first=prism?Crystal("KDP",new(0,1,0)):Crystal("CALCITE",new(cube?1:0,1,1));
            var second=prism?Crystal(key=="jointCross"?"CALCITE":"KDP",new(1,0,0)):air;
            foreach(var segment in segments.Skip(2))
            {
                var p=segment.GetProperty("segmentParent").GetInt32();
                var parent=segments[p];
                var obj=parent.GetProperty("hitObj").GetInt32();
                var inside=parent.GetProperty("insideOf").GetInt32();
                if (obj!=(cube?3:2) && !(prism&&obj==3) || parent.GetProperty("status").ToString().Contains("Ghosted")) continue;
                if (!prism && segment.GetProperty("insideOf").GetInt32()!=0 && inside!=0) continue;
                if (prism && segment.GetProperty("status").ToString().Contains("Ghosted")) continue;
                var from=inside==0?air:inside==3&&prism?second:first;
                bool joint=prism&&inside==2&&obj==3;
                var to=inside==0?first:joint?second:air;
                double? ideal=!prism?null:joint?(key=="jointCoated"?.95:null):.99999999;
                Vector3D Vec(JsonElement e,string x,string y,string z)=>new(e.GetProperty(x).GetDouble(),e.GetProperty(y).GetDouble(),e.GetProperty(z).GetDouble());
                var power=parent.GetProperty("intensity").GetDouble();
                var f=new NonSequentialFieldState(new(Vec(parent,"exr","eyr","ezr")/Math.Sqrt(power),Vec(parent,"exi","eyi","ezi")/Math.Sqrt(power)),new(default,default),"zrd");
                var d=Vec(parent,"l","m","n");
                var normal=Vec(parent,"xNorm","yNorm","zNorm");
                var rays=NonSequentialCrystal.Split(from,parent.GetProperty("status").ToString().Contains("Extraordinary"),to,d,normal,f,ideal);
                var actual=rays.Single(s=>!s.Reflected&&s.Extraordinary==segment.GetProperty("status").ToString().Contains("Extraordinary"));
                var delta=actual.Direction-Vec(segment,"l","m","n");
                var dp=Math.Abs(actual.Fraction-segment.GetProperty("intensity").GetDouble()/power);
                var di=Math.Abs(actual.PhaseIndex-segment.GetProperty("index").GetDouble());
                records.Add(new {wave,p,inside,obj,actual.Extraordinary,directionError=delta.Length,fractionError=dp,indexError=di});
            }
        }
        results.Add(new {key,records});
    }
    File.WriteAllText("boundary.json",JsonSerializer.Serialize(results));
 }
}
