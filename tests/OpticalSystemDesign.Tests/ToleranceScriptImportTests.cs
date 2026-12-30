using System.Text;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class ToleranceScriptImportTests
{
    internal const string Script = "! Portable two-step alignment\r\nCLEARCOMP\r\nLOADMERIT \"C:\\native\\Gap Setup.MF\"\r\nCOMP 2 0\r\nOPTIMIZE 4\r\nCLEARCOMP\r\nLOADMERIT Focus.ZMX\r\nCOMP 6 0\r\nOPTIMIZE 4\r\nCLEARCOMP\r\nLOADMERIT Acceptance.ZMX\r\nGETMERIT";

    [Fact]
    public async Task ScriptLoadsSelectedZmxTablesAndRunsTheMappedStages()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var optic = Optic.CreateCookeTriplet();
        var count = optic.SurfaceGroup.Items.Count;
        var first = GlobalCoordinateMetrics.Vertex(optic, optic.SurfaceGroup.Items[3]).Z;
        var image = GlobalCoordinateMetrics.Vertex(optic, optic.SurfaceGroup.Items[^1]).Z;
        var capture = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_TSC_CAPTURE_DIR");
        var directory = capture ?? Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var paths = new List<string>();
        try
        {
            var tables = new Dictionary<string, ToleranceMeritTableDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, surface, target) in new[] { ("Gap Setup", 3, first + .05),
                         ("Focus", count - 1, image + .1), ("Acceptance", count - 1, image + .125) })
            {
                var path = Path.Combine(directory, name + ".zmx");
                paths.Add(path);
                await File.WriteAllTextAsync(path, MeritZmx(count, surface, target), Encoding.Unicode);
                tables.Add(name, new(name, await new ZemaxZmxImporter().ReadMeritTableAsync(path, count)));
            }
            var source = Path.Combine(directory, "two-stage.tsc");
            paths.Add(source);
            await File.WriteAllTextAsync(source, Script);
            var result = ToleranceScriptImporter.Preview(await File.ReadAllTextAsync(source), tables, count, [], null, .2);
            Assert.True(result.CanImport, string.Join(Environment.NewLine, result.Lines.Where(row => row.BlocksImport)));
            Assert.Equal(4, result.Iterations);
            Assert.Equal(new[] { "Gap Setup", "Focus" }, result.Stages.Select(stage => stage.MeritTable!.Name));
            Assert.Equal(new[] { 2, 6 }, result.Compensators.Select(row => row.SurfaceNumber));
            var options = TolerancingPanel.ApplyScriptOptions(TolerancingRunWindow.DefaultOptions() with
            {
                Criterion = ToleranceCriterion.Mtf,
                YieldLimit = .4,
                Mode = ToleranceAnalysisMode.InverseLimit
            }, result);
            Assert.Equal(0, options.YieldLimit);
            Assert.Equal(ToleranceAnalysisMode.Sensitivity, options.Mode);
            var revision = app.Events.Revision;
            var request = new TolerancingRequestDto(2, 0, 0, 1, 51, options.CompensationIterations,
                [new(1, true, ToleranceOperandKind.Thickness, 2, .04, .04)],
                Criterion: options.Criterion, YieldLimit: .01, MaxDegreeOfParallelism: 1,
                Mode: options.Mode, CompensationAlgorithm: options.CompensationAlgorithm,
                AdditionalCompensators: options.AdditionalCompensators, StageObjectives: options.StageObjectives, MeritTable: options.MeritTable);
            var validation = app.Tolerancing.ValidateStudy(request);
            Assert.True(validation.IsValid, string.Join("; ", validation.Messages));
            var run = await app.Tolerancing.RunAsync(request);
            var trial = Assert.Single(run.TrialRows);
            Assert.All(trial.Stages!, stage => Assert.InRange(stage.Criterion, 0, 1e-6));
            Assert.Equal(new[] { "Gap Setup", "Focus" }, trial.Stages!.Select(stage => stage.MeritTableName));
            Assert.InRange(Math.Abs(trial.CriterionValue!.Value - .025), 0, 1e-6);
            Assert.False(trial.Passed);
            Assert.Equal(revision, app.Events.Revision);
            var archive = Path.Combine(directory, "imported-script.startolsample.json");
            paths.Add(archive);
            await app.Tolerancing.SaveSampleAsync(run.WorstSample!, archive);
            using var other = WorkbenchApplication.Create("tessar");
            Assert.True((await other.Tolerancing.ReplaySampleAsync(archive)).MatchesRecorded);
        }
        finally
        {
            if (capture is null)
            {
                foreach (var path in paths) File.Delete(path);
                Directory.Delete(directory);
            }
        }
    }

    [Fact]
    public void UnsafeOrUnmappedLinesNeverProduceAnApplicablePreview()
    {
        var tables = NamedTables();
        var preview = ToleranceScriptImporter.Preview(Script + "\nSAVE -2\nOPENFILE \"test.dat\" EXE", tables, 8, [], null, .2);
        Assert.False(preview.CanImport);
        Assert.Equal(new[] { 13, 14 }, preview.Lines.Where(row => row.BlocksImport).Select(row => row.Number));
        Assert.Throws<ArgumentException>(() => TolerancingPanel.ApplyScriptOptions(TolerancingRunWindow.DefaultOptions(), preview));
        Assert.True(ToleranceScriptImporter.Preview(Script.Replace("COMP 6 0", "CPAR 6 1"), tables, 8, [], null, .2).CanImport);
        Assert.True(ToleranceScriptImporter.Preview(Script.Replace("OPTIMIZE 4", "OPTIMIZE 0"), tables, 8, [], null, .2).CanImport);
        Assert.False(ToleranceScriptImporter.Preview(Script.Replace("COMP 6 0", "COMP 6 0\nOPTIMIZE 5"), tables, 8, [], null, .2).CanImport);
        Assert.False(ToleranceScriptImporter.Preview(Script.Replace("COMP 6 0", "COMP 2 0"), tables, 8, [], null, .2).CanImport);
        Assert.False(ToleranceScriptImporter.Preview(Script.Replace("Focus.ZMX", "\"D:\\other\\Gap Setup.MF\""), tables, 8, [], null, .2).CanImport);
        var missing = ToleranceScriptImporter.Preview(Script, new Dictionary<string, ToleranceMeritTableDto>(), 8, [], null, 0);
        Assert.Equal(3, missing.Lines.Count(row => row.Status == "缺少评价表"));
        Assert.Contains(missing.Lines, row => row.Status == "缺少行程");
    }

    [Fact]
    public async Task ScriptPerturbationSkipsNominalAndReportArchiveUsesOnlyFileLeaf()
    {
        using var app = WorkbenchApplication.Create("cooke");
        const string script = """
            LOADMERIT "Gap Setup.MF"
            OPENFILE "D:\archive\test.dat" TXT
            HEADER "sample"
            QUIET ON
            FORMAT 18.9
            PERTURB 0 2 0 0 0 2.5 .025 .025
            REPORT "before" 1
            COMP 6 0
            OPTIMIZE-OD 2
            REPORT "after" 0
            CLOSEFILE
            QUIET OFF
            GETMERIT
            REPORT "done" -1
            """;
        var preview = ToleranceScriptImporter.Preview(script, NamedTables(), 8, [], null, .1);
        Assert.True(preview.CanImport, string.Join(", ", preview.Lines.Where(line => line.BlocksImport)));
        var request = new TolerancingRequestDto(2, 0, 0, 1, 51, preview.Iterations,
            [new(1, true, ToleranceOperandKind.Thickness, 2, .01, .01)], Criterion: ToleranceCriterion.SystemMerit,
            Mode: ToleranceAnalysisMode.SkipSensitivity, AdditionalCompensators: preview.Compensators,
            StageObjectives: preview.Stages, MeritTable: preview.FinalMeritTable);
        var result = await app.Tolerancing.RunAsync(request);
        var nominal = Assert.Single(result.NominalStages!).ScriptOutput!;
        var trial = Assert.Single(Assert.Single(result.TrialRows).Stages!).ScriptOutput!;
        Assert.Equal("done", trial.Last().Text);
        Assert.Equal(.035, double.Parse(trial[1].FileText, System.Globalization.CultureInfo.InvariantCulture)
            - double.Parse(nominal[1].FileText, System.Globalization.CultureInfo.InvariantCulture), 8);
        using var stream = new MemoryStream();
        ToleranceScriptFiles.WriteArchive(stream, "report", result);
        stream.Position = 0;
        using var zip = new System.IO.Compression.ZipArchive(stream);
        using var reader = new StreamReader(zip.GetEntry("script/test.dat")!.Open());
        var data = await reader.ReadToEndAsync();
        Assert.DoesNotContain("before", data);
        Assert.Equal(1, data.Split("sample").Length - 1);
        Assert.Contains(trial[1].FileText, data);
        var file = Path.GetTempFileName();
        try
        {
            await app.Tolerancing.SaveSampleAsync(result.WorstSample!, file);
            var replay = await app.Tolerancing.ReplaySampleAsync(file);
            Assert.True(replay.MatchesRecorded);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void StagesPreserveTheirOwnAlgorithmCyclesAndParameterTargets()
    {
        var script = Script.Replace("COMP 6 0", "COMP 6 1\nCOMP 6 2\nCPAR 6 1\nCPAR 6 2")
            .Replace("OPTIMIZE 4\r\nCLEARCOMP\r\nLOADMERIT Acceptance", "OPTIMIZE-OD\r\nCLEARCOMP\r\nLOADMERIT Acceptance");
        var preview = ToleranceScriptImporter.Preview(script, NamedTables(), 8, [], null, .001);
        Assert.True(preview.CanImport, string.Join(" ", preview.Lines.Where(line => line.BlocksImport)));
        Assert.Equal(4, preview.Stages[0].Cycles);
        Assert.Equal(ToleranceCompensationAlgorithm.DampedLeastSquares, preview.Stages[0].Algorithm);
        Assert.Equal(0, preview.Stages[1].Cycles);
        Assert.Equal(ToleranceCompensationAlgorithm.OrthogonalDescent, preview.Stages[1].Algorithm);
        Assert.Equal(ToleranceCompensatorKind.Curvature, preview.Compensators[1].Kind);
        Assert.Equal(ToleranceCompensatorKind.Conic, preview.Compensators[2].Kind);
        Assert.Equal(ToleranceCompensatorKind.Parameter, preview.Compensators[3].Kind);
        Assert.Equal(2, preview.Compensators[4].ParameterIndex);
        Assert.False(ToleranceScriptImporter.Preview(script.Replace("CPAR 6 1", "CPAR 6 0"), NamedTables(), 8, [], null, .1).CanImport);
        Assert.False(ToleranceScriptImporter.Preview(script.Replace("OPTIMIZE 4", "OPTIMIZE 460"), NamedTables(), 8, [], null, .1).CanImport);
    }

    [Fact]
    public void ConfigurationCompensatorsUseTheSelectedThicknessRow()
    {
        var tables = NamedTables();
        var script = Script.Replace("COMP 6 0", "CMCO 1 2");
        var rows = new[] { new MultiConfigurationOperandRowDto(1, MultiConfigurationParameterKind.Thickness, 6, [42, 42.5], [false, false], [null, null]) };
        var selected = new ToleranceConfigurationSettingsDto(ToleranceConfigurationScope.Selected, [1, 2]);
        var preview = ToleranceScriptImporter.Preview(script, tables, 8, rows, selected, .12);
        Assert.True(preview.CanImport);
        var mapped = Assert.Single(preview.ConfigurationCompensators);
        Assert.Equal(new ToleranceMceAdjustmentDto(2, 1, 6, -.12, .12, true, 2), mapped);
        Assert.False(ToleranceScriptImporter.Preview(script, tables, 8, rows, selected with { Configurations = [1] }, .12).CanImport);
        var options = TolerancingPanel.ApplyScriptOptions(TolerancingRunWindow.DefaultOptions() with
        {
            ConfigurationSettings = selected with { MceRows = [new(1, 1, 6, -.03, .03)] }
        }, preview);
        Assert.Equal(new[] { false, true }, options.ConfigurationSettings!.MceRows!.Select(row => row.Compensator));
    }

    private static string MeritZmx(int count, int surface, double target) =>
        "MODE SEQ\nUNIT MM\n" + string.Concat(Enumerable.Range(0, count).Select(index => $"SURF {index}\n  TYPE STANDARD\n"))
        + FormattableString.Invariant($"GLCZ {surface} 0 0 0 0 0 {target:R} 1 0 0\n");

    [Fact]
    public async Task ScriptReportsBufferedStandardZernikesWithoutOptimization()
    {
        using var app = WorkbenchApplication.Create("cooke");
        const string script = """
            GETMERIT
            FORMAT .9
            REPORT "compute" SZERNIKE 0 1 1 1 4
            REPORT_NB "Z4" SZERNIKE 4
            PERTURB 0 2 0 0 1 0 .025 .025
            REPORT "again" SZERNIKE 4
            REPORT "metric" 0
            """;
        var active = NamedTables()["Gap Setup"];
        var preview = ToleranceScriptImporter.Preview(script, NamedTables(), 8, [], null, 0, active);
        Assert.True(preview.CanImport, string.Join(", ", preview.Lines.Where(line => line.BlocksImport)));
        Assert.False(ToleranceScriptImporter.Preview(script.Replace("SZERNIKE 4", "SZERNIKE 5"),
            NamedTables(), 8, [], null, 0, active).CanImport);
        var request = new TolerancingRequestDto(2, 0, 0, 2, 51, preview.Iterations,
            [new(1, true, ToleranceOperandKind.Thickness, 2, .01, .01)], Criterion: ToleranceCriterion.SystemMerit,
            Mode: ToleranceAnalysisMode.SkipSensitivity, AdditionalCompensators: preview.Compensators,
            StageObjectives: preview.Stages, MeritTable: preview.FinalMeritTable);
        var result = await app.Tolerancing.RunAsync(request);
        var nominal = Assert.Single(result.NominalStages!).ScriptOutput!;
        var trial = Assert.Single(result.TrialRows.First().Stages!).ScriptOutput!;
        Assert.Equal(3, trial.Count);
        Assert.Equal(trial[0].FileText, trial[1].FileText);
        Assert.NotEqual(nominal[0].FileText, trial[0].FileText);
        Assert.Equal(.035, double.Parse(trial[2].FileText, System.Globalization.CultureInfo.InvariantCulture)
            - double.Parse(nominal[2].FileText, System.Globalization.CultureInfo.InvariantCulture), 8);
    }

    [Fact]
    public async Task PerturbThreeTargetsOnlyTheSpecifiedConfiguration()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var second = app.MultiConfiguration.Add();
        app.MultiConfiguration.ReplaceOperandRows([new(MultiConfigurationParameterKind.Thickness, 2)], app.Events.Revision);
        // UI configuration indices are zero-based. TSC configuration numbers start at one.
        app.MultiConfiguration.SetThickness(second, 2, app.Prescription.GetSurfaces()[2].Thickness + .1);
        var settings = new ToleranceConfigurationSettingsDto(ToleranceConfigurationScope.All);
        var preview = ToleranceScriptImporter.Preview($"PERTURB 3 {second + 1} 1 0 1 0 .025 .025\nGETMERIT",
            NamedTables(), 8, app.MultiConfiguration.GetOperandRows(), settings, 0, NamedTables()["Gap Setup"]);
        Assert.True(preview.CanImport, string.Join(", ", preview.Lines.Where(line => line.BlocksImport)));
        var request = new TolerancingRequestDto(2, 0, 0, 1, 31, preview.Iterations,
            [new(1, true, ToleranceOperandKind.Thickness, 1, .01, .01)], Criterion: ToleranceCriterion.SystemMerit,
            Mode: ToleranceAnalysisMode.SkipSensitivity, ConfigurationSettings: settings,
            StageObjectives: preview.Stages, MeritTable: preview.FinalMeritTable);
        var result = await app.Tolerancing.RunAsync(request);
        var trial = Assert.Single(result.TrialRows).Configurations!;
        Assert.Equal(.125, trial[1].Criterion - trial[0].Criterion, 8);
    }

    internal static Dictionary<string, ToleranceMeritTableDto> NamedTables() =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Gap Setup"] = ExampleTable("Gap Setup", 3),
            ["Focus"] = ExampleTable("Focus", 7),
            ["Acceptance"] = ExampleTable("Acceptance", 7)
        };

    private static ToleranceMeritTableDto ExampleTable(string name, int surface) => new(name,
        [OpticalSystemDesign.Core.Serialization.MeritOperandSnapshot.FromDefinition(
            new OpticalSystemDesign.Core.Optimization.MeritOperandDefinition { Type = "GLCZ", Surface = surface })]);
}
