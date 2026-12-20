using Avalonia.Controls;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class MicroOpticsWindow
{
    private Func<NanoScene>? _readInspector;
    private CancellationTokenSource? _spectrumCancellation;
    private Button _stopSpectrum = null!;
    private Button _fdtdButton = null!, _rcwaButton = null!;
    private string SolverLabel
    {
        get
        {
            if (_scene.Solver == NanoSolver.Rcwa) return $"RCWA ±{_scene.FourierOrder}";
            try
            {
                var mesh = NanoSpectrumSolver.PlanMesh(_scene);
                string mode = _scene.AutoMesh ? Text("自动细化网格") : Text("网格间距");
                string step = mesh.CoarseStep is double coarse ? $"{coarse:G5} → {mesh.Step:G5}" : $"{mesh.Step:G5}";
                string method = _scene.BlochBand == null ? "FDTD" : "Bloch FDTD";
                return $"{method} · {mode} Z {step} nm · {_scene.TimeWindowFs:G5} fs" +
                    (_scene.SubpixelInterfaces ? " · " + Text("亚网格材料边界") : "") +
                    (mesh.Limited ? " · " + Text("受计算量限制，未达到目标间距。") : "");
            }
            catch (InvalidDataException) { return "FDTD"; } // The calculation reports the full diagnostic.
        }
    }
    private string ModeLabel => _scene.Solver == NanoSolver.Fdtd && _scene.BlochBand is { } band
        ? $"{SolverLabel} · θ {_scene.IncidenceDegrees:G6}°  φ {_scene.AzimuthDegrees:G6}° · {band.FirstNm}–{band.LastNm} nm"
        : SolverLabel + " · " + (_scene.IncidenceDegrees == 0
        ? Text("XY 周期 · 正入射 · 450–750 nm")
        : $"XY · θ {_scene.IncidenceDegrees:G6}°  φ {_scene.AzimuthDegrees:G6}° · 450–750 nm");
    private string _spectrumStatus = "就绪";
    internal Task SpectrumCalculation { get; private set; } = Task.CompletedTask;

    private void RunSpectrum(NanoSolver? solver = null)
    {
        if (_inGrating) ShowGrating(false);
        if (_resultPage != 3) SelectOutput(0);
        ApplyEdits(solver);
    }

    private void ApplyEdits(NanoSolver? solver = null)
    {
        try
        {
            var next = (_readInspector?.Invoke() ?? _scene).Validate();
            if (solver.HasValue) next = next with { Solver = solver.Value };
            bool detector = _selection is "transmission" or "reflection" or "monitor";
            if (detector) SelectOutput(3);
            bool reuse = _spectrum.Data.Count > 0 && _spectrumCancellation == null &&
                (next with
                {
                    TransmittedDetector = _scene.TransmittedDetector,
                    ReflectedDetector = _scene.ReflectedDetector,
                    Wavelength = _scene.Wavelength
                }) == _scene && !solver.HasValue && (detector || _selection == "source");
            if ((next with { Structures = _scene.Structures }) != _scene ||
                !next.Structures.SequenceEqual(_scene.Structures))
            {
                _history.Push(_scene);
                _redo.Clear();
                _scene = next;
                SelectNode(_selection, _object);
            }
            if (reuse)
                PublishSpectrum(_spectrum.Data.Select(p => p.WithDetectors(_scene)).ToArray(), _spectrumStatus,
                    keepWavelength: detector);
            else StartSpectrum();
        }
        catch (InvalidDataException e)
        {
            _spectrumCancellation?.Cancel();
            _spectrumCancellation = null;
            _stopSpectrum.IsEnabled = false;
            PublishSpectrum([], "请检查对象属性后重新运行。");
            Report(e.Message);
        }
    }

    private void StartSpectrum()
    {
        _spectrumCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _spectrumCancellation = cancellation;
        _stopSpectrum.IsEnabled = true;
        _fdtdButton.Classes.Set("accent", _scene.Solver == NanoSolver.Fdtd);
        _rcwaButton.Classes.Set("accent", _scene.Solver == NanoSolver.Rcwa);
        if (!_inGrating) _modeInfo.Text = ModeLabel;
        PublishSpectrum([], "正在计算光谱…");
        SpectrumCalculation = CalculateSpectrumAsync(_scene, cancellation);
    }

    private async Task CalculateSpectrumAsync(NanoScene scene, CancellationTokenSource cancellation)
    {
        // An undo can restore the very same scene instance while a previous scan is finishing.
        bool Current() => !_closed && ReferenceEquals(_spectrumCancellation, cancellation);
        try
        {
            int last = 0;
            var progress = new Progress<NanoProgress>(p =>
            {
                if (!Current() || _inGrating || cancellation.IsCancellationRequested) return;
                int percent = 100 * p.Completed / p.Total;
                if (percent <= last) return;
                last = percent;
                string detail = p.Wavelength is int nm
                    ? $"  ·  {nm} nm  ·  {(p.IsS ? "s" : "p")}  ·  {p.ElapsedFs:F0} fs" : "";
                _message.Text = $"{Text("正在计算光谱…")}  {percent}%{detail}";
            });
            var samples = await Task.Run(() => NanoSpectrumSolver.Calculate(scene, scene.Solver, scene.FourierOrder,
                progress, cancellation.Token), cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (Current()) PublishSpectrum(samples, SpectrumStatus(samples));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (Current()) PublishSpectrum([], "光谱计算已停止。");
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or ArithmeticException or NotSupportedException)
        {
            if (Current())
            {
                PublishSpectrum([], "光谱计算失败，请查看运行日志。");
                Report(e.Message);
            }
        }
        finally
        {
            if (Current())
            {
                _spectrumCancellation = null;
                _stopSpectrum.IsEnabled = false;
            }
            cancellation.Dispose();
        }
    }

    private static bool IsPulseColumn(string? key) => key is "Method" or "PulseT" or "PulseR" or "PulseCheck";
    private static bool IsMeshColumn(string? key) => key is "CoarseT" or "CoarseR" or "PowerChange" or "MeshCheck";
    private static bool IsPolarizedMeshColumn(string? key) => key is "PPowerChange" or "SPowerChange";

    private static string SpectrumStatus(NanoSpectrumSample[] samples)
    {
        if (samples.FirstOrDefault()?.MeshReview is { } mesh)
        {
            int verified = samples.Count(s => s.MeshReview!.Consistent && s.Cutoff == null);
            int cutoff = samples.Count(s => s.Cutoff != null);
            var message = string.Format(Text("双网格 {0} → {1} nm，通过 {2}/{3} 点。详情见数据表。"),
                mesh.CoarseStepNm.ToString("G5"), mesh.FineStepNm.ToString("G5"), verified, samples.Length - cutoff);
            return cutoff == 0 ? message : message + " " + Text("截止点另行核验，计算方法见表。");
        }
        bool complete = samples.All(s => s.Resolved);
        if (samples.Any(s => s.Cutoff?.VerifiedFourierOrder != null))
            return "二维截止点采用多阶 RCWA 核验，未通过的点留空。原始 FDTD 功率见数据表。";
        if (samples.Any(s => s.Cutoff?.VerifiedStepNm != null))
            return complete ? "截止附近采用 FDFD，原始 FDTD 功率见数据表。" :
                "截止附近采用 FDFD，未通过核验的波长留空。原始 FDTD 功率见数据表。";
        if (samples.Any(s => s.Cutoff != null))
            return "截止附近未能核验，相关波长留空。原始 FDTD 功率见数据表。";
        if (!complete) return "留空的波长未通过检查。请延长采样时间或细化网格。";
        return samples.Length == NanoSpectrumSolver.Count ? "光谱计算完成，共 301 个波长点。" :
            string.Format(Text("光谱计算完成，共 {0} 个波长点。"), samples.Length);
    }

    private void PublishSpectrum(NanoSpectrumSample[] samples, string status, bool keepWavelength = false)
    {
        _spectrumStatus = status;
        _spectrum.ShowSpectrum(samples, _scene.Wavelength, status);
        _expandedSpectrum.ShowSpectrum(samples, _scene.Wavelength, status);
        bool mesh = samples.Any(s => s.MeshReview != null);
        bool bloch = _scene.Solver == NanoSolver.Fdtd && _scene.BlochBand != null;
        bool reviewed = mesh || samples.Any(s => s.Cutoff != null || (bloch && !s.Resolved));
        foreach (var column in _previewTable.Columns.OfType<DataGridTextColumn>())
            if (column.Binding is Avalonia.Data.Binding binding)
            {
                if (IsPulseColumn(binding.Path)) column.IsVisible = reviewed;
                if (IsMeshColumn(binding.Path)) column.IsVisible = mesh;
                if (IsPolarizedMeshColumn(binding.Path)) column.IsVisible = mesh && bloch;
                if (binding.Path?.StartsWith("BlochReview.", StringComparison.Ordinal) == true)
                    column.IsVisible = bloch && samples.Length > 0;
                if (binding.Path?.StartsWith("Polarized.", StringComparison.Ordinal) == true)
                    column.IsVisible = samples.Any(s => s.Polarized != null);
            }
        _previewTable.ItemsSource = !reviewed && samples.All(s => s.Resolved) ? samples : samples.Select(s => new
        {
            s.Wavelength,
            Polarized = s.Resolved ? s.Polarized : null,
            s.OriginalSample().BlochReview,
            Method = !s.Resolved ? NanoSpectrum.UnresolvedLabel(s) :
                s.Cutoff?.VerifiedFourierOrder is int order ? $"RCWA ±{order}" : s.Cutoff?.VerifiedStepNm is double step
                ? $"FDFD {step:G4} nm" : bloch ? "Bloch FDTD" : _scene.Solver == NanoSolver.Fdtd ? "FDTD" : "RCWA",
            Transmission = s.Resolved ? s.Transmission : (double?)null,
            Reflection = s.Resolved ? s.Reflection : (double?)null,
            DetectedTransmission = s.Resolved ? s.DetectedTransmission : (double?)null,
            DetectedReflection = s.Resolved ? s.DetectedReflection : (double?)null,
            PowerBalance = s.Resolved ? s.PowerBalance : (double?)null,
            PulseT = s.MeshReview?.Fine.Transmission ?? s.Cutoff?.Pulse.Transmission ?? (bloch ? s.Transmission : (double?)null),
            PulseR = s.MeshReview?.Fine.Reflection ?? s.Cutoff?.Pulse.Reflection ?? (bloch ? s.Reflection : (double?)null),
            PulseCheck = s.OriginalSample().BlochReview is { } timing && timing.P.Stable != timing.S.Stable
                ? (timing.P.Stable ? "s " : "p ") + Text("未收敛") :
                !bloch && s.MeshReview == null && s.Cutoff == null ? "" :
                Text((s.MeshReview?.TimeStable ?? s.OriginalSample().Resolved) ? "通过" : "未收敛"),
            CoarseT = s.MeshReview?.Coarse.Transmission,
            CoarseR = s.MeshReview?.Coarse.Reflection,
            PowerChange = s.MeshReview?.MaximumPowerChange,
            PPowerChange = s.MeshReview?.PPowerChange,
            SPowerChange = s.MeshReview?.SPowerChange,
            MeshCheck = s.MeshReview == null ? "" : s.Cutoff != null ? Text("截止区") :
                s.Resolved ? Text("通过") : NanoSpectrum.UnresolvedLabel(s)
        }).ToArray();
        UpdateAngleData(status, keepWavelength);
        if (!_inGrating) Report(status, ModeLabel);
    }
}
