using OpticalSystemDesign.Core.Services;
namespace OpticalSystemDesign.Core.NonSequential;

// Validation only. Randomized equal-area cells with independent permutations
// for spectral probability, XY face, depth, and solid angle (cos theta, phi).
internal sealed class StratifiedVolume : Random
{
    readonly Random stream;
    readonly int[]? spectrum;
    readonly int[] face, depth, solidAngle;
    readonly int n, rows;
    int current, coordinate, required;
    public StratifiedVolume(Random random, int count, bool multi) : base(0)
    {
        stream=random;
        n=count;
        rows=(int)Math.Sqrt(n);
        if (multi) spectrum=Permutation();
        face=Permutation();
        depth=Permutation();
        solidAngle=Permutation();
    }
    int[] Permutation()
    {
        var a=new int[n];
        for (int i=0;i<n;++i)
        {
            if((i&65535)==0) ComputationCancellation.ThrowIfCancellationRequested();
            int j=(int)stream.NextInt64(i+1L);
            a[i]=a[j]; a[j]=i;
        }
        return a;
    }
    public void Begin(int index)
    {
        if (coordinate!=required) throw new InvalidOperationException("Incorrect number of emission dimensions");
        current=index;
        coordinate=spectrum==null ? 1 : 0;
        required=6;
    }
    public override double NextDouble()
    {
        double u=stream.NextDouble();
        return coordinate++ switch
        {
            0=>(spectrum![current]+u)/n,
            1=>Pair(face[current],u,true),
            2=>Pair(face[current],u,false),
            3=>(depth[current]+u)/n,
            4=>Pair(solidAngle[current],u,true),
            5=>Pair(solidAngle[current],u,false),
            _=>throw new InvalidOperationException("Unexpected emission dimension")
        };
    }
    // Row k contains w(k) cells. Its height is w(k)/n. Each cell, including
    // those in a shorter row when n is not a square, has area 1/n.
    double Pair(int cell,double u,bool first)
    {
        long row=((long)cell*rows+rows-1)/n;
        long lo=row*n/rows, width=(row+1)*n/rows-lo;
        return first ? (lo+width*u)/n : (cell-lo+u)/width;
    }
}
