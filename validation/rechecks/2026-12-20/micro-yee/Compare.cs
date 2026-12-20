using System.Globalization;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
using var reference = new StreamReader(args[0]);
if (reference.ReadLine() != "nm,cells,z,y,x,axis,inverse,xy") throw new InvalidDataException("Unexpected Meep header");
Console.WriteLine("nm,cells,sites,max_diagonal_error,max_xy_error");
bool seams = args.Length > 1 && args[1] == "periodic";
int[] wavelengths = seams ? [574] : [568, 573, 574];
int[] grids = seams ? [24, 30] : [15, 18, 24, 30, 36, 40];
foreach (int nm in wavelengths)
    foreach (int n in grids)
        NanoFdtd.Compare(reference, nm, n, seams);
if (!reference.EndOfStream) throw new InvalidDataException("Surplus Meep rows");

namespace OpticalSystemDesign.MicroOptics
{
    internal sealed partial class NanoFdtd
    {
        internal static void Compare(TextReader reference, int nm, int n, bool seams)
        {
            var scene = NanoScene.Example with
            {
                Structures = seams ?
                [
                    NanoStructure.Pillars with { Radius = 62 },
                    NanoStructure.Pillars with { X = 133, Y = -53, Radius = 46 },
                    NanoStructure.Pillars with
                    {
                        Shape = NanoShape.Box, Material = NanoMaterial.Silica, X = -46, Y = 121, Width = 74, Length = 86
                    }
                ] : [NanoStructure.Pillars with { Radius = nm == 568 ? 95 : 90 }],
                Solver = NanoSolver.Fdtd, BlochBand = new(nm, nm), AutoMesh = false,
                MeshStep = 300d / n, TimeWindowFs = 100, SubpixelInterfaces = true,
                IncidenceDegrees = 30, AzimuthDegrees = 45
            };
            var cell = new NanoUnitCell(scene);
            var grid = Plan(cell);
            new BlochYee(cell, grid, nm, false, true, default).Compare(reference, nm, n, seams);
        }

        private sealed partial class BlochYee
        {
            internal void Compare(TextReader reference, int nm, int n, bool seams)
            {
                if (n != _nx || n != _ny || _parity != 0) throw new InvalidDataException();
                double maxDiagonal = 0, maxXy = 0;
                int sites = 0, start = seams ? -n / 2 : 0;
                foreach (int z in new[] { -n, -n + 1, 0, n - 1, n })
                {
                    int k = _grid.Top - (z + n);
                    var xy = _mixed[k]?.Where(t => t.Axis == 0).ToDictionary(t => t.I, t => t.Here * 4);
                    for (int y = start; y < n / 2; y++)
                        for (int x = start; x < n / 2; x++)
                            for (int a = 0; a < 3; a++)
                            {
                                // The local k index grows down, so the positive-z
                                // half-edge starts at the next lower index.
                                int i = Index(x + n / 2, y + n / 2, a == 2 ? k - 1 : k);
                                double off = a == 0 ? xy?.GetValueOrDefault(i) ?? 0 : 0;
                                string key = $"{nm},{n},{z},{y},{x},{a}";
                                string[] row = reference.ReadLine()?.Split(',') ?? throw new EndOfStreamException(key);
                                if (row.Length != 8 || string.Join(',', row, 0, 6) != key) throw new InvalidDataException(key);
                                maxDiagonal = Math.Max(maxDiagonal, Math.Abs(_inverse[a][i] - double.Parse(row[6])));
                                maxXy = Math.Max(maxXy, Math.Abs(off - double.Parse(row[7])));
                                sites++;
                            }
                }
                Console.WriteLine($"{nm},{n},{sites},{maxDiagonal:R},{maxXy:R}");
                if (!(maxDiagonal <= 1e-10 && maxXy <= 1e-10)) throw new InvalidDataException("Tensor mismatch");
            }
        }
    }
}
