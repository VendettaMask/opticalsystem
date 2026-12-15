using System.Globalization;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.StrayLight;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed class StrayLightPlot(bool curve) : TemplatedControl
{
    private Housing? _model;
    private DirectionResult? _selected;
    private IReadOnlyList<DirectionResult> _rows=[];
    private readonly List<(Point At,DirectionResult Row)> _points=[];
    public Action<DirectionResult>? Pick { get; init; }
    internal bool Full { get; set; }
    private double _zoom=1;
    private Vector _pan;
    private Point? _drag;
    private double _fitScale,_centerZ;
    private Diaphragm? _inspected;
    private bool _showEdge;

    internal void Fit()
    {
        _inspected=null;_zoom=1;_pan=default;InvalidateVisual();
    }
    internal void Inspect(Seat front,Seat back)
    {
        if(_fitScale<=0 || _model==null) return;
        _inspected=null;
        double lo=Math.Min(front.Inner,back.Inner),hi=Math.Max(front.Outer,back.Outer);
        double horizontal=Bounds.Width*.45/Math.Max(2,back.Z-front.Z);
        double vertical=Bounds.Height*.60/Math.Max(1,hi-lo);
        _zoom=Math.Clamp(Math.Min(horizontal,vertical)/_fitScale,1,32);
        _pan=new Vector(_centerZ-(front.Z+back.Z)/2,(lo+hi)/2)*(_fitScale*_zoom);
        InvalidateVisual();
    }

    internal void Inspect(Diaphragm aperture)
    {
        if(_fitScale<=0 || _model==null || aperture.Radius is not double radius) return;
        // First show the entire radial section from the throat to the two
        // seats. Double-tap the same row again to inspect the bevel itself.
        _showEdge=aperture.OuterRadius==null || (_inspected==aperture && !_showEdge);
        _inspected=aperture;
        double span=_showEdge?0:aperture.OuterRadius!.Value-radius;
        if(!_showEdge && aperture.RetainerNumber is int retainer)
            span=_model.Parts[retainer-1].MaxRadius-radius;
        _zoom=Math.Clamp((Bounds.Height-48)/(_fitScale*Math.Max(span*1.2,Math.Max(2,aperture.Thickness*8))),1,64);
        _pan=new Vector(_centerZ-aperture.Z,radius+span/2)*(_fitScale*_zoom);
        InvalidateVisual();
    }

    internal void Update(Housing? model,IReadOnlyList<DirectionResult> rows, DirectionResult? selected)
    {
        if(model!=_model) Fit();
        _model=model; _rows=rows; _selected=selected; InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if(!curve && _model!=null && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            if(e.ClickCount==2) Fit();
            else {_drag=e.GetPosition(this);e.Pointer.Capture(this);}
            e.Handled=true;
        }
        if (!curve || _points.Count==0) return;
        var p=e.GetPosition(this);
        Pick?.Invoke(_points.MinBy(x=>Math.Pow(x.At.X-p.X,2)+Math.Pow(x.At.Y-p.Y,2)).Row);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if(curve || _model==null) return;
        var next=Math.Clamp(_zoom*Math.Pow(1.2,e.Delta.Y),1,64);
        var anchor=e.GetPosition(this)-new Rect(Bounds.Size).Center;
        _pan=next==1?default:anchor-(anchor-_pan)*(next/_zoom);
        _zoom=next;InvalidateVisual();e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if(_drag is not {} last) return;
        var p=e.GetPosition(this);
        _pan+=p-last;_drag=p;InvalidateVisual();e.Handled=true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if(_drag!=null) {_drag=null;e.Pointer.Capture(null);}
        base.OnPointerReleased(e);
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _drag=null;base.OnPointerCaptureLost(e);
    }

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        var w=Bounds.Width;var h=Bounds.Height;
        _points.Clear();
        if (_model is not { } model || w<130 || h<60) return;
        var ink=Foreground??Brushes.Gray;
        var outline=new Pen(ink,1);
        var accent=new SolidColorBrush(ScientificColorMaps.ColorFor(ScientificColorMap.Viridis,.52));
        var warm=new SolidColorBrush(ScientificColorMaps.ColorFor(ScientificColorMap.Inferno,.72));
        void Label(string s,double x,double y)
        {
            var text=new FormattedText(s,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                new Typeface(FontFamily),FontSize,ink);
            dc.DrawText(text,new(Math.Clamp(x,1,Math.Max(1,w-text.Width-2)),y));
        }
        if(curve)
        {
            if (_rows.Count==0) return;
            var lo=_rows.Min(r=>r.Theta);var hi=_rows.Max(r=>r.Theta);
            var positive=_rows.Where(r=>r.Pst>0).Select(r=>Math.Log10(r.Pst)).ToArray();
            double max=Math.Ceiling(positive.DefaultIfEmpty(0).Max());
            double min=Math.Min(max-1,Math.Floor(positive.DefaultIfEmpty(-1).Min()));
            const int left=68;double bottom=h-29;
            dc.DrawLine(outline,new(left,15),new(left,bottom));
            dc.DrawLine(outline,new(left,bottom),new(w-15,bottom));
            Label($"1e{max:0}",2,5);Label($"1e{min:0}",2,bottom-28);Label("0",left-20,bottom-8);
            Label($"{lo:G5}°",left-8,bottom+3);Label($"θ  {hi:G5}°",w-80,bottom+3);
            foreach(var group in _rows.GroupBy(r=>r.Theta==0 ? _selected?.Phi??0:r.Phi))
            {
                Point? previous=null;
                var pen=new Pen(group.Key==_selected?.Phi?accent:ink,group.Key==_selected?.Phi?2:1);
                foreach(var r in group)
                {
                    var p=new Point(hi==lo?(left+w-15)/2:left+(w-15-left)*(r.Theta-lo)/(hi-lo),
                        r.Pst>0 ? 15+(max-Math.Log10(r.Pst))/(max-min)*(bottom-36):bottom);
                    _points.Add((p,r));
                    if(previous is {} q && r.Pst>0) dc.DrawLine(pen,q,p);
                    previous=r.Pst>0?p:null;
                    bool selected=r==_selected;
                    dc.DrawEllipse(selected?warm:pen.Brush,null,p,selected?5:2.8,selected?5:2.8);
                }
            }
            return;
        }
        using var clip=dc.PushClip(new Rect(Bounds.Size));
        var first=model.EntryZ;
        var end=Full ? model.SensorZ : model.Parts.Select(p=>p.Z1).DefaultIfEmpty(model.Section.MaximumZ).Max();
        var extent=model.Parts.Select(p=>p.MaxRadius).DefaultIfEmpty(model.Section.Interfaces.Max(f=>f.MechanicalSemiDiameterMillimeters)).Max();
        if(Full) extent=Math.Max(extent,model.SensorWidth/2);
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(Bounds.Size));
        _fitScale=Math.Min((w-52)/(end-first),(h-54)/(2*extent));
        var scale=_fitScale*_zoom;
        if(scale<=0) return;
        _centerZ=(end+first)/2;
        Point Plot(double z,double y)=>new(w/2+_pan.X+(z-_centerZ)*scale,h/2+_pan.Y-y*scale);
        var stopInk=new SolidColorBrush(ink is ISolidColorBrush fg && fg.Color.R>150
            ?Color.FromRgb(255,143,201):Color.FromRgb(173,34,104));
        var main=_inspected??model.Diaphragms.FirstOrDefault(d=>d.Role==ApertureRole.SystemStop)??model.Diaphragms.FirstOrDefault();
        double top=0;
        if(main!=null && Math.Abs(Plot(main.Z,0).X-w/2)<w/2)
        {
            var id=main.Surface is int n?$"S{n}  ":"";
            var size=main.Radius is double radius?$"  Ø{2*radius:G6} mm":"";
            var thickness=main.Thickness>0?$"   t {main.Thickness:G5} mm":"";
            var width=main.ClampWidth is double band?$"   {UiLocalization.Text("夹持宽度")} {band:G5} mm":"";
            var name=StrayLightWindow.ApertureName(main);
            foreach(var value in new[]{id+name+size+thickness+width,id+name+size+thickness,id+name+size,id+size})
            {
                var caption=new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                    new Typeface(FontFamily),FontSize,stopInk);
                if(caption.Width>w-4) continue;
                double x=Plot(main.Z,0).X;
                dc.DrawText(caption,new(Math.Clamp(x-caption.Width/2,2,w-caption.Width-2),1));
                top=caption.Height+3;
                break;
            }
        }
        using var sectionClip=dc.PushClip(new Rect(0,top,w,Math.Max(0,h-top)));
        dc.DrawLine(new Pen(ink,1,DashStyle.Dash),Plot(first,0),Plot(end,0));
        void Polygon(List<Point> pts,IBrush fill,int hatch=0,Pen? border=null)
        {
            var g=new StreamGeometry();
            using(var c=g.Open())
            {
                c.BeginFigure(pts[0],true);
                foreach(var p in pts.Skip(1)) c.LineTo(p);
                c.EndFigure(true);
            }
            dc.DrawGeometry(fill,border??outline,g);
            if(hatch==0) return;
            using var inside=dc.PushGeometryClip(g);
            var bounds=g.Bounds;
            var hatchPen=new Pen(ink,.6);
            bounds=bounds.Intersect(new Rect(Bounds.Size));
            for(double x=bounds.Left-bounds.Height;x<bounds.Right+bounds.Height;x+=7)
                dc.DrawLine(hatchPen,new(x,bounds.Top),new(x+hatch*bounds.Height,bounds.Bottom));
        }
        static bool Plate(HousingPart p)=>p.Kind is PartKind.Diaphragm or PartKind.GapBaffle;
        foreach(var piece in model.Parts.Where(p=>!Plate(p)))
        foreach(int sign in new[]{1,-1})
            Polygon(piece.Profile.Select(p=>Plot(p.Z,sign*p.R)).ToList(),
                new SolidColorBrush(piece.Kind==PartKind.Barrel && ink is ISolidColorBrush color?color.Color:accent.Color,
                    piece.Kind==PartKind.Barrel?.22:piece.Kind==PartKind.Sleeve?.69:.36),
                piece.Kind==PartKind.Barrel?1:-1);
        // Draw the actual plate last so neither spacer outline hides a thin
        // section. Do not substitute a vertical stroke or an oversized dot.
        foreach(var piece in model.Parts.Where(Plate))
        foreach(int sign in new[]{1,-1})
            Polygon(piece.Profile.Select(p=>Plot(p.Z,sign*p.R)).ToList(),stopInk,0,new Pen(stopInk,.65));
        var groupModel=model.Section;
        List<Point> Surface(int index)
        {
            var face=groupModel.Interfaces[index];
            int steps=(int)Math.Clamp(48*Math.Sqrt(_zoom),48,384);
            var profile=face.Profile!;
            return Enumerable.Range(-steps,2*steps+1).Select(k=>profile.CapRadius*(k/(double)steps))
                .Prepend(-profile.Radius).Append(profile.Radius).Distinct()
                .Select(r=>Plot(profile.Z(Math.Abs(r)),r)).ToList();
        }
        for(int j=0;j<groupModel.Interfaces.Count-1;j++)
            if(!groupModel.IsAmbientRegion(j))
                Polygon(Surface(j).Concat(Surface(j+1).AsEnumerable().Reverse()).ToList(),
                    new SolidColorBrush(accent.Color,.16));
        if(Full) dc.DrawLine(new Pen(warm,3),Plot(model.SensorZ,model.SensorWidth/2),Plot(model.SensorZ,-model.SensorWidth/2));
        if(_selected is {} row)
        {
            using var raysClip=dc.PushClip(new Rect(Plot(first,0).X,0,(end-first)*scale,h-24));
            double angle=row.Phi*Math.PI/180;
            foreach(var ray in row.Paths)
            {
                var pen=new Pen(ray.Stray?warm:accent,1.15);
                Point? prev=null;
                foreach(var point in ray.Points)
                {
                    var p=Plot(point.Z,point.X*Math.Cos(angle)+point.Y*Math.Sin(angle));
                    if(prev is {} q && point.Z>=first)
                    {
                        if(q.X<Plot(first,0).X && p.X>q.X) q+= (p-q)*((Plot(first,0).X-q.X)/(p.X-q.X));
                        dc.DrawLine(pen,q,p);
                    }
                    prev=p;
                }
            }
        }
        foreach(var mount in model.Mounts)
        foreach(var seat in new[]{mount.Front,mount.Back})
        foreach(int sign in new[]{1,-1})
        {
            if(seat.BearingWidth>0)
                dc.DrawLine(new Pen(warm,3),Plot(seat.Z,sign*seat.Inner),Plot(seat.Z,sign*seat.Outer));
            else dc.DrawEllipse(warm,null,Plot(seat.Z,sign*seat.Radius),2.5,2.5);
        }
        foreach(var d in model.Diaphragms)
        {
            if(d.Radius is not double radius) continue;
            foreach(int sign in new[]{1,-1})
            {
                var edge=Plot(d.Z,sign*radius);
                if(d.Mount==ApertureMount.Integral && d.PartNumber is int number)
                {
                    var profilePoints=model.Parts[number-1].Profile;
                    for(int j=1;j<profilePoints.Count-1;j++)
                    {
                        if(profilePoints[j]!=(d.Z,radius)) continue;
                        var a=profilePoints[j-1];var b=profilePoints[j+1];
                        var bevelPen=new Pen(stopInk,1.25);
                        dc.DrawLine(bevelPen,Plot(a.Z,sign*a.R),edge);
                        dc.DrawLine(bevelPen,edge,Plot(b.Z,sign*b.R));
                        break;
                    }
                }
                if(d.Mount!=ApertureMount.Plate && _selected==null)
                {
                    // A witness mark locates a short curved rim or a bare
                    // reference at the correct height without implying a plate.
                    dc.DrawLine(new Pen(stopInk,1),edge-new Vector(6,0),edge+new Vector(6,0));
                }
                if(d.Mount==ApertureMount.Surface && d.Surface is int i && model.Section.Interfaces[i-1].Profile is {} profile)
                {
                    var last=edge;
                    for(int j=1;j<=24 && radius<profile.Radius;j++)
                    {
                        double r=Math.Min(profile.Radius,radius+(profile.Radius-radius)*j/24);
                        var next=Plot(profile.Z(r),sign*r);
                        dc.DrawLine(new Pen(stopInk,2),last,next);
                        last=next;
                    }
                }
            }
        }
        if(_selected==null && _showEdge && _inspected is {Mount:ApertureMount.Plate,
            FrontZ:double front,RearZ:double rear,Radius:double hole} plate)
        {
            // Dimension the parallel faces, not the asymmetric bevel tip.
            var a=Plot(front,hole);
            var b=Plot(rear,hole);
            var text=new FormattedText($"{plate.Thickness:G5} mm",CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,new Typeface(FontFamily),FontSize,ink);
            double y=a.Y+Math.Max(20,text.Height);
            if(b.X-a.X>10 && a.X>15 && b.X+text.Width+24<w && a.Y>top && y+text.Height<h)
            {
                var pen=new Pen(ink,.9);
                foreach(var (p,side) in new[]{(a,-1),(b,1)})
                {
                    dc.DrawLine(pen,new(p.X,p.Y+2),new(p.X,y+6));
                    dc.DrawLine(pen,new(p.X,y),new(p.X+side*5,y-2));
                    dc.DrawLine(pen,new(p.X,y),new(p.X+side*5,y+2));
                }
                dc.DrawLine(pen,new(a.X-12,y),new(b.X+12,y));
                dc.DrawText(text,new(b.X+16,y-text.Height/2));
            }
        }
        if(_zoom!=1 || _pan!=default) return;
        if(!Full && model.Parts.Count>0 && h>=220 && w-(end-first)*scale>335 &&
            model.Parts.Count(NeedsLabel)<=8)
        {
            var visible=model.Parts.Where(NeedsLabel).ToArray();
            var targets=visible.Select(p=>(Part:p,At:Anchor(p))).OrderBy(t=>t.At.Z).ToArray();
            int leftCount=targets.Length/2;
            var items=targets.Take(leftCount).OrderByDescending(t=>t.At.R)
                .Concat(targets.Skip(leftCount).OrderBy(t=>t.At.R)).ToArray();
            for(int i=0;i<items.Length;i++)
            {
                var (part,target)=items[i];
                bool left=i<leftCount;
                var at=Plot(target.Z,(left?1:-1)*target.R);
                double y=left ? 36+i*31 : h-45-(items.Length-1-i)*31;
                var x=left?Plot(first,0).X-30:Plot(end,0).X+30;
                var pen=new Pen(accent,1);
                dc.DrawLine(pen,at,new(x,y));
                dc.DrawEllipse(accent,null,at,2,2);
                Label($"{part.Number}  {StrayLightWindow.PartName(part.Kind)}",left?x-124:x+6,y-10);
            }
        }
        Label($"Z  {first:G5} mm",8,h-23);
        Label($"Z  {end:G5} mm",w-112,h-23);
        static bool NeedsLabel(HousingPart p)=>p.Kind is not (PartKind.Baffle or PartKind.Diaphragm or PartKind.GapBaffle);
    }

    // Use the middle of an actual solid interval. The bounding box centre
    // of a stepped sleeve or a tapered spacer may lie entirely in air.
    private static (double Z,double R) Anchor(HousingPart part)
    {
        var stations=part.Profile.Select(v=>v.Z).Distinct().Order().ToArray();
        double largest=0;
        var result=part.Profile[0];
        foreach(var (lo,hi) in stations.Zip(stations.Skip(1)))
        {
            double z=(lo+hi)/2;
            var hits=part.Profile.Zip(part.Profile.Skip(1)).Where(e=>(e.First.Z>z)!=(e.Second.Z>z))
                .Select(e=>e.First.R+(e.Second.R-e.First.R)*(z-e.First.Z)/(e.Second.Z-e.First.Z)).Order().ToArray();
            for(int i=0;i+1<hits.Length;i+=2)
            {
                double area=(hi-lo)*(hits[i+1]-hits[i]);
                if(area<=largest) continue;
                largest=area;result=(z,(hits[i]+hits[i+1])/2);
            }
        }
        return result;
    }
}
