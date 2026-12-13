using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Raytrace;
var root = "artifacts/validation/accuracy-20261212/study";
var opt = new JsonSerializerOptions{PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals};
foreach(var input in args.Skip(1)){
 int attempt = int.Parse(input);
 var job = JsonDocument.Parse(File.ReadAllText($"{root}/analyses/{attempt:D4}/request.json")).RootElement;
 var name = job.GetProperty("request").GetProperty("canonicalAnalysisKey").GetString();
 var optic = Optic.FromSnapshot(JsonSerializer.Deserialize<OpticSnapshot>(File.ReadAllText(job.GetProperty("snapshotPath").GetString()),opt));
 var watch=Stopwatch.StartNew();
 using var measurement=SequentialTraceMeasurement.Begin();
 using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(int.Parse(args[0])));
 using var token=ComputationCancellation.Push(cts.Token);
 object Info()=>new{attempt,seconds=watch.Elapsed.TotalSeconds,rays=measurement.RayCount,cpus=Environment.ProcessorCount};
 var observer=(AsyncLocal<Action<FourierValidationStep,AnalysisData,IReadOnlyList<FftPupilSampling>>>)typeof(FourierValidationOptions).GetField("TrialObservation",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
 observer.Value=(step,data,phase)=>Console.WriteLine(JsonSerializer.Serialize(new {info=Info(),step,phase},opt));
 BaseAnalysis Create(int n)=>attempt==499 ? new FftPsfCrossSectionAnalysis(optic,n,n*2,wavelengthNumber:2,fieldNumber:1) : new DiffractionEncircledEnergyAnalysis(optic,n,64,401,2,1,"encircled","centroid",5);
 try {
 var v=new FourierResultValidationAnalysis(optic,name,32,Create,new(FourierSamplingMode.Adaptive,attempt==499?4096:2048));
 var result=v.GenerateData();
 Console.WriteLine(JsonSerializer.Serialize(new {info=Info(),result.Outcome,result.OutcomeReason,report=result.Values.GetValueOrDefault("FourierSamplingValidation"),pupil=result.Values.GetValueOrDefault("StreamedFourierPupil"),points=result.PlotSeries.Select(series=>series.Points.Count)},opt));
 } catch(OperationCanceledException) {Console.WriteLine(JsonSerializer.Serialize(new {info=Info(),cancel=true},opt));}
}
