using OpticalSystemDesign.Core.NonSequential;
using System.Text.Json;

static object Check(int n,bool multi)
{
    int rows=(int)Math.Sqrt(n);
    var a=new StratifiedVolume(new Random(1),n,multi);
    var b=new StratifiedVolume(new Random(1),n,multi);
    bool[][] used=[new bool[n],new bool[n],new bool[n],new bool[n]];
    double[] x=new double[6],sum=new double[6];
    double[,] prod=new double[6,6];
    int blue=0;
    for(int j=0;j<n;j++)
    {
        a.Begin(j); b.Begin(j);
        for(int k=multi?0:1;k<6;k++)
        {
            x[k]=a.NextDouble();
            if(x[k]!=b.NextDouble() || !(x[k]>=0 && x[k]<1))throw new Exception("Seed or range");
            sum[k]+=x[k];
            for(int q=0;q<=k;q++)prod[k,q]+=x[k]*x[q];
        }
        int Cell(double u,double v)
        {
            long r=(long)((Math.Floor(n*u)+1)*rows-1)/n;
            var start=r*n/rows;
            var end=(r+1)*n/rows;
            return (int)(start+Math.Floor(v*(end-start)));
        }
        void Mark(int k,int p)
        {
            if(used[k][p]) throw new Exception("Duplicate stratum");
            used[k][p]=true;
        }
        if(multi)
        {
            Mark(0,(int)(x[0]*n));
            if (x[0]<.5)blue++;
        }
        Mark(1,Cell(x[1],x[2]));
        Mark(2,(int)(x[3]*n));
        Mark(3,Cell(x[4],x[5]));
    }
    for(int k=multi?0:1;k<4;k++)if(used[k].Any(v=>!v))throw new Exception("Missing stratum");
    if(multi && Math.Abs(blue-(double)n/2)>.5)throw new Exception("Incorrect spectral counts");
    var peak=0.0;
    for(int k=multi?0:1;k<6;k++)
    for(int q=multi?0:1;q<k;q++)
        peak=Math.Max(peak,Math.Abs((prod[k,q]/n-sum[k]/n*(sum[q]/n))*12));
    return new {n,multi,rows,blue,means=sum.Select(v=>v/n),peakNormalizedCovariance=peak};
}
int[] counts=[1,2,7,10,101,4096,65537,1000000];
File.WriteAllText(args[0],JsonSerializer.Serialize(
    from n in counts from multi in new[]{false,true} select Check(n,multi),
    new JsonSerializerOptions{WriteIndented=true}));
