using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Tests;

public class EdgeProbe
{
    [Theory]
    [InlineData("Beam Expander")]
    [InlineData("Binocular_System")]
    public void ReplayFullField(string name)
    {
        const int w = 640, h = 480;
        string dir = Environment.GetEnvironmentVariable("EDGE_PROBE")!;
        for (int ch = 0; ch < 3; ch++)
        {
            string data = $"{name}-{ch}.bin";
            using var input = new BinaryReader(File.OpenRead(Path.Combine(dir,"..","seq","Probe","bin","latest",data)));
            var map = new (double X, double Y)[h,w];
            for(int r=0;r<h;r++)
            for(int c=0;c<w;c++)
                map[r,c] = (2*input.ReadDouble()/(w-1)-1, 2*input.ReadDouble()/(h-1)-1);
            double[,] Read(int height, int width)
            {
                var target = new double[height,width];
                for(int r=0;r<height;r++)
                for(int c=0;c<width;c++) target[r,c] = input.ReadDouble();
                return target;
            }
            var inputPlane = Read(h+2,w+2);
            var concentration = Read(3,3);
            double[,] output = ImageSimulationEngine.WarpImage(inputPlane,map,true,32,true,concentration);
            using var stream = new BinaryWriter(File.Create(Path.Combine(dir,"bin",data)));
            foreach(double v in output)
            {
                Assert.True(v>=0 && double.IsFinite(v));
                stream.Write(v);
            }
        }
    }
}
