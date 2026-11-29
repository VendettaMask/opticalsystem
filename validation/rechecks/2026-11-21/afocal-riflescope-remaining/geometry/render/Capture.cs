using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Tests;

var output=Path.GetFullPath("validation/rechecks/2026-11-21/afocal-riflescope-remaining/geometry");
var original=Path.GetFullPath("validation/rechecks/2026-11-21/all-output-visual-comparison/representative-six/afocal-riflescope/workbench");
Directory.CreateDirectory(output);
var json=new JsonSerializerOptions { WriteIndented=true, NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
var optic=OpticalFormatCatalog.Import(File.ReadAllText("src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal/Afocal Riflescope.ZMX"),".zmx");
var runtime=new WorkbenchRuntime(optic);
Dictionary<string,string> Settings(string slug)=>File.Exists(Path.Combine(original,slug+"-settings.json"))
    ? JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(Path.Combine(original,slug+"-settings.json")))! : new();
AnalysisData RecordedData(string slug)
{
    var data=JsonSerializer.Deserialize<AnalysisData>(File.ReadAllText(Path.Combine(output,slug+".json")),json)!;
    object Primitive(JsonElement e)=>e.ValueKind switch
    {
        JsonValueKind.Number=>e.TryGetInt32(out var i)?(object)i:e.GetDouble(),
        JsonValueKind.True=>true,JsonValueKind.False=>false,JsonValueKind.String=>e.GetString()!,
        _=>throw new InvalidOperationException("Only primitive RMS-map metadata is replayed")
    };
    return data with {Values=data.Values.ToDictionary(x=>x.Key,x=>x.Value is JsonElement e?Primitive(e):x.Value)};
}
AnalysisView RecordedView(string key,AnalysisData data)
{
    var flags=BindingFlags.Static|BindingFlags.NonPublic;
    var values=(IEnumerable<KeyValuePair<string,object>>)typeof(WorkbenchRuntime).GetMethod("DisplayAnalysisValues",flags)!.Invoke(null,[key,data])!;
    var formatter=typeof(WorkbenchRuntime).GetMethod("FormatAnalysisRow",flags)!;
    var rows=values.Select(pair=>(AnalysisRow)formatter.Invoke(null,formatter.GetParameters().Length==3?[key,pair,data]:[key,pair])!).ToArray();
    var name=(string)typeof(WorkbenchRuntime).GetMethod("DisplayAnalysisName",flags)!.Invoke(null,[data.Name])!;
    var report=(string)typeof(WorkbenchRuntime).GetMethod("FormatAnalysisData",flags)!.Invoke(null,[key,data])!;
    return new(name,rows,report,data.PlotSeries.FirstOrDefault(),data.PlotSeries,data.PlotOptions??new(),data.PlotPanes??[],data.PlotPaneColumns,data.Table);
}
if(args[0]=="checks")
{
    var results=new List<object>();var failures=0;
    void Run(string name,Action action) { try {action();results.Add(new{name,status="passed"});Console.WriteLine("PASS "+name);} catch(Exception e) {failures++;results.Add(new{name,status="failed",error=e.ToString()});Console.WriteLine("FAIL "+name+": "+e.Message);} }
    var t=new AfocalRmsReferenceTests();
    for(var w=1;w<=3;w++) {var selected=w;Run("colour field RMS cross-interface "+w,()=>t.EachColourFieldScanAgreesWithTheSameMonochromaticMetric(selected));}
    Run("focal reference sphere cross-interface",t.FocalMonochromaticFieldCurvesRetainTheSameMetricContract);
    Run("angular tangent / finite object grid units",t.AngularGridDistortionKeepsTangentCoordinatesDimensionless);
    Run("polychromatic common chief and independent colours",t.SpectralMixtureRetainsTheCommonReferenceAndIndependentColourCurves);
    Run("wrapper and prescription invariance",t.TheWavefrontWrapperUsesTheSameCorrectedCurvesWithoutChangingThePrescription);
    Run("8 display / 37 fitted Fringe coefficients cross-interface",t.DisplayingEightFringeTermsUsesTheSameCompleteFitAsTheCoefficientTable);
    Run("Core fit default / display bounds",t.GeneralFringeFitDefaultsRemainExplicitAndDisplayedTermsCannotExceedTheFit);
    File.WriteAllText(Path.Combine(output,"checks.json"),JsonSerializer.Serialize(new {runner="direct invocation of xUnit assertions; not VSTest",results},json));Environment.ExitCode=failures==0?0:1;
    return;
}
var jobs=new List<(string Key,string Slug,Dictionary<string,string> Settings)>();
foreach(var (key,slug) in new[]{("RMS vs Field","rms-vs-field"),("RMS Wavefront vs Field","rms-wavefront-vs-field"),("Zernike vs Field","zernike-vs-field"),("RMS vs Focus","rms-vs-focus"),("RMS Field Map","rms-field-map")})
    jobs.Add((key,slug+"-latest",Settings(slug)));
var waveSettings=Settings("rms-vs-wavelength");waveSettings["Data"]="wavefront";waveSettings["Reference"]="chief";
jobs.Add(("RMS vs Wavelength","rms-vs-wavelength-aligned",waveSettings));
var throughSettings=Settings("through-focus");throughSettings["DefocusStepMicrometers"]="5000";throughSettings["PlotScaleMicrometers"]=(10000*Math.PI*1000/(180*3600)).ToString("R",System.Globalization.CultureInfo.InvariantCulture);
jobs.Add(("Through Focus","through-focus-aligned",throughSettings));
var fullSettings=Settings("full-field-aberration");fullSettings["DisplayAs"]="图标";jobs.Add(("Full Field Aberration","full-field-aberration-aligned",fullSettings));
jobs.Add(("Grid Distortion","grid-distortion-latest",Settings("grid-distortion")));
var mapSettings=Settings("rms-field-map");mapSettings["XFieldSamples"]="20";mapSettings["YFieldSamples"]="20";jobs.Add(("RMS Field Map","rms-field-map-aligned",mapSettings));
if(args[0]=="data")
{
    var inventory=JsonDocument.Parse(File.ReadAllText("validation/rechecks/2026-11-21/afocal-riflescope-remaining/inventory.json"));
    foreach(var item in inventory.RootElement.GetProperty("outputs").EnumerateArray().Where(x=>x.GetProperty("group").GetString()=="geometry"))
    {
        var key=item.GetProperty("key").GetString()!;var slug=item.GetProperty("slug").GetString()!;
        if(item.GetProperty("index").GetInt32()<=3 || key=="Color Focus Shift") continue;
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try {var data=runtime.BuildAnalysisData(key,Settings(slug),cancel.Token);File.WriteAllText(Path.Combine(output,slug+"-data.json"),JsonSerializer.Serialize(data,json));Console.WriteLine("DATA "+key+": "+data.Outcome+" "+data.OutcomeReason);}
        catch(Exception e) {File.WriteAllText(Path.Combine(output,slug+"-error.txt"),e.ToString());Console.WriteLine("ERROR "+key+": "+e.Message);}
    }
    return;
}
using var session=SafeHeadlessUnitTestSession.StartNew(typeof(Probe));
await session.Dispatch(()=>
{
    ThemeApplicationService.Apply(Avalonia.Application.Current!,"Light");
    using var app=WorkbenchApplication.Create();
    foreach(var (key,slug,settings) in jobs)
    {
        if(args.Length>1 && args[1]=="remaining" && key is "RMS vs Field" or "RMS Wavefront vs Field" or "Zernike vs Field" or "RMS vs Focus")continue;
        if(args.Length>1 && args[1]!="remaining" && args[1]!=slug)continue;
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var replay=key=="RMS Field Map";
        var data=replay?RecordedData(slug):runtime.BuildAnalysisData(key,settings,cancel.Token);
        if(!replay)File.WriteAllText(Path.Combine(output,slug+".json"),JsonSerializer.Serialize(data,json));
        File.WriteAllText(Path.Combine(output,slug+"-settings.json"),JsonSerializer.Serialize(settings,json));
        var view=WorkbenchMapper.ToAnalysisViewDto(replay?RecordedView(key,data):runtime.BuildAnalysisView(key,settings,cancel.Token)) with
        { PresentationKind=WorkbenchAnalysisCatalog.PresentationKind(key) };
        if(replay)File.WriteAllText(Path.Combine(output,slug+"-render-data-source.json"),JsonSerializer.Serialize(new {mode="re-render recorded product AnalysisData through original Runtime formatting and product presentation kind",source=slug+".json",presentationKind=view.PresentationKind.ToString()},json));
        var content=(Control)typeof(AnalysisPanel).GetMethod("BuildResultContent",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[view,app.Documents.GetSnapshot() with {Name="Afocal Riflescope.ZMX"},DateTimeOffset.Now,null])!;
        var window=new Window {Width=1260,Height=900,Content=content};
        try {window.Show();Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();
            if(key is "RMS vs Field" or "RMS Wavefront vs Field")
            {
                var boxes=window.GetVisualDescendants().OfType<CheckBox>().ToArray();
                var poly=Assert.Single(boxes,b=>b.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Poly"));
                Assert.Equal(4,boxes.Length);
                var plot=Assert.Single(window.GetVisualDescendants().OfType<AnalysisPlotControl>());
                Assert.Equal(4,plot.Series.Count);
                poly.IsChecked=false;Dispatcher.UIThread.RunJobs();Assert.Equal(3,plot.Series.Count);Assert.DoesNotContain(plot.Series,s=>s.Name=="Poly");
                poly.IsChecked=true;Dispatcher.UIThread.RunJobs();Assert.Equal(4,plot.Series.Count);
                File.WriteAllText(Path.Combine(output,slug+"-legend-check.json"),JsonSerializer.Serialize(new {key,checkboxes=4,polyToggleHiddenCurveCount=3,polyToggleRestoredCurveCount=4,status="passed"},json));
            }
            if(key=="Through Focus")
            {
                var caption=Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text?.Contains("←",StringComparison.Ordinal)==true).Text!;
                Assert.Contains("D",caption);Assert.DoesNotContain("µm",caption);
                Assert.All(view.PlotPanes,p=>Assert.Equal("Diopter",p.DefocusUnit.ToString()));
                File.WriteAllText(Path.Combine(output,slug+"-unit-check.json"),JsonSerializer.Serialize(new {status="passed",caption,defocusUnit="D",spotCoordinateUnit="mrad"},json));
            }
            using var image=new RenderTargetBitmap(new PixelSize(1260,900),new Vector(96,96));image.Render(window);image.Save(Path.Combine(output,slug+".png"),PngBitmapEncoderOptions.Default);Console.WriteLine("CAPTURE "+slug+": "+data.Outcome);}
        finally {window.Close();}
    }
},CancellationToken.None);
public sealed class Probe {public static AppBuilder BuildAvaloniaApp()=>AppBuilder.Configure<global::OpticalSystemDesign.App.App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions {UseHeadlessDrawing=false});}



