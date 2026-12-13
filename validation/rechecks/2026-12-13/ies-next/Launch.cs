using OpticalSystemDesign.Core.NonSequential;
var source = new PhotometricSourceDistribution(File.ReadAllText(Path.Combine(args[0], "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Objects/Sources/IESNA/Projector.ies")));
var sobol = new NonSequentialSobolSource(1);
using var output = new BinaryWriter(File.Create(args[1]));
for (int i=0;i<1_000_000;i++)
{
    sobol.BeginRay(i);
    var dir=source.Next(sobol);
    output.Write(dir.X);
    output.Write(dir.Y);
    output.Write(dir.Z);
    sobol.BeginRay(i);
    var uv=sobol.PointCoordinates();
    output.Write(uv.U);
    output.Write(uv.V);
}
