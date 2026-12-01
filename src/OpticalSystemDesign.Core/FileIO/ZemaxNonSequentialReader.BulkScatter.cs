using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static (NonSequentialBulkScatter? Model,HashSet<ZemaxNscRecord> Rows) ReadBulkScatter(IReadOnlyList<ZemaxNscRecord> rows,double scale)
    {
        var properties=rows.Where(r=>r.Keyword=="NSOB").ToArray();var mapped=new HashSet<ZemaxNscRecord>();
        if(properties.Length==0)return(null,mapped);
        var header=properties.Single(r=>r.Values.FirstOrDefault()=="0");var v=header.Values;
        if(v.Count!=6||v[1]!="1"||v[2]!="0"||Number(v[5])!=0)return(null,mapped);
        foreach(var row in properties.Where(r=>!ReferenceEquals(r,header)))
            if(row.Values.Count!=2||Integer(row.Values[0]) is <1 or >16||Number(row.Values[1])!=0)return(null,[]);
        mapped.UnionWith(properties);
        return(new(Number(v[3])*scale,Number(v[4])),mapped);
    }

    private static HashSet<ZemaxNscRecord> EmptyDiffractionProperties(IReadOnlyList<ZemaxNscRecord> rows)
    {
        var properties=rows.Where(r=>r.Keyword=="NSOF").ToArray();
        if(properties.Length==0)return [];
        var header=properties.SingleOrDefault(r=>r.Values.FirstOrDefault()=="0");
        if(header?.Values is not ["0","0","0","0"])return [];
        if(properties.Where(r=>!ReferenceEquals(r,header)).Any(r=>r.Values.Count!=2
            ||Integer(r.Values[0]) is not ((>=101 and <=140) or (>=201 and <=240))||Number(r.Values[1])!=0))return [];
        return properties.ToHashSet();
    }
}
