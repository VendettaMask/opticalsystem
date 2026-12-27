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
    private static string S4FormName(NanoS4Form form) => form switch
    {
        NanoS4Form.Closed => Text("闭式直接法"),
        NanoS4Form.Normal => Text("闭式 · 法向"),
        NanoS4Form.Vector => Text("闭式 · 矢量"),
        NanoS4Form.Jones => Text("闭式 · Jones"),
        NanoS4Form.Fft => "FFT",
        NanoS4Form.FftNormal => Text("FFT · 法向"),
        NanoS4Form.FftVector => Text("FFT · 矢量"),
        NanoS4Form.FftJones => "FFT · Jones",
        NanoS4Form.Subpixel => Text("亚像素平滑"),
        NanoS4Form.Experimental => Text("实验 FMM"),
        _ => throw new ArgumentOutOfRangeException(nameof(form))
    };

    private string RcwaLabel => _scene.Precision?.CircularNormals == true ? Text("RCWA 圆柱法向分解") :
        _scene.S4 is { } options ? $"RCWA · {S4FormName(options.Form)}" + (options.Lanczos ? " · Lanczos" : "") +
            (options.Circular ? " · " + Text("圆形傅里叶截断") : "") : "RCWA";
    private string RcwaOrder(int m) => _scene.RcwaOptions.Circular ? $"M={m}" : $"±{m}";
    private string SolverLabel
    {
        get
        {
            if (_scene.Solver == NanoSolver.Rcwa)
                return $"{RcwaLabel} {RcwaOrder(_scene.Precision?.HighestOrder ?? _scene.FourierOrder)}";
            try
            {
                var mesh = NanoSpectrumSolver.PlanMesh(_scene);
                string mode = _scene.AutoMesh ? Text("自动细化网格") : Text("网格间距");
                string step = mesh.CoarseStep is double coarse ? $"{coarse:G5} → {mesh.Step:G5}" : $"{mesh.Step:G5}";
                string method = _scene.BlochBand == null && _scene.Precision == null ? "FDTD" : "Bloch FDTD";
                return $"{method} · {mode} Z {step} nm · {_scene.TimeWindowFs:G5} fs" +
                    (_scene.SubpixelInterfaces ? " · " + Text("亚网格材料边界") : "") +
                    (mesh.Limited ? " · " + Text("受计算量限制，未达到目标间距。") : "");
            }
            catch (InvalidDataException) { return "FDTD"; } // The calculation reports the full diagnostic.
        }
    }
    private string ModeLabel => _scene.Precision is { } local
        ? $"{SolverLabel} · {Text("局部精度核验")} · θ {_scene.IncidenceDegrees:G6}°  φ {_scene.AzimuthDegrees:G6}° · {local.FirstNm}–{local.LastNm} nm · Δλ {local.StepNm} nm"
        : _scene.Solver == NanoSolver.Fdtd && _scene.BlochBand is { } band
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
                int percent = (int)(100L * p.Completed / p.Total);
                if (percent <= last) return;
                last = percent;
                string detail = p.FourierOrder is int order ? $"  ·  {p.Wavelength} nm  ·  RCWA {RcwaOrder(order)}" : p.Wavelength is double nm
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
    private static bool IsDirectColumn(string? key) => key is "DirectT" or "DirectR" or "DirectChange";
    private static bool IsOrderColumn(string? key) => IsDirectColumn(key) ||
        key is "OrderP" or "OrderS" or "LowT" or "MiddleT" or "HighT" or "LowR" or "MiddleR" or "HighR";

    private string SpectrumStatus(NanoSpectrumSample[] samples)
    {
        if (samples.FirstOrDefault(s => s.OrderReview != null)?.OrderReview is { } order)
            return string.Format(Text("RCWA {0}、{1}、{2} 阶，通过 {3}/{4} 点。原值见数据表。"),
                RcwaOrder(order.LowOrder), RcwaOrder(order.MiddleOrder), RcwaOrder(order.HighOrder),
                samples.Count(s => s.Resolved), samples.Length);
        if (samples.FirstOrDefault()?.MeshReview is { } mesh)
        {
            int verified = samples.Count(s => s.MeshReview!.Consistent && s.Cutoff == null);
            int cutoff = samples.Count(s => s.Cutoff != null);
            var message = string.Format(Text("双网格 {0} → {1} nm，通过 {2}/{3} 点。详情见数据表。"),
                mesh.CoarseStepNm.ToString("G5"), mesh.FineStepNm.ToString("G5"), verified, samples.Length - cutoff);
            if (cutoff == 0) return message;
            if (samples.All(s => s.Cutoff?.Verified != true))
                return (cutoff == samples.Length ? "" : message + " ") +
                    Text("截止附近未能核验，相关波长留空。原始 FDTD 功率见数据表。");
            return message + " " + Text("截止点另行核验，计算方法见表。");
        }
        if (samples.Any(s => s.RcwaCutoffUnresolved))
            return Text("RCWA 截止点未能核验，相关波长留空。");
        if (samples.Any(s => s.RcwaPowerInvalid)) return Text("RCWA 功率校验未通过的波长留空。");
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
        var firstReview = samples.FirstOrDefault(s => s.OrderReview != null)?.OrderReview;
        bool orders = firstReview != null;
        bool rcwaGap = samples.Any(s => s.RcwaCutoffUnresolved || s.RcwaPowerInvalid);
        bool bloch = _scene.Solver == NanoSolver.Fdtd && (_scene.BlochBand != null || _scene.Precision != null);
        bool reviewed = mesh || samples.Any(s => s.Cutoff != null || (bloch && !s.Resolved));
        foreach (var column in _previewTable.Columns.OfType<DataGridTextColumn>())
            if (column.Binding is Avalonia.Data.Binding binding)
            {
                if (IsPulseColumn(binding.Path)) column.IsVisible = reviewed || ((orders || rcwaGap) && binding.Path == "Method");
                if (IsOrderColumn(binding.Path))
                    column.IsVisible = orders && (!IsDirectColumn(binding.Path) || firstReview?.Direct != null);
                if (IsMeshColumn(binding.Path)) column.IsVisible = mesh;
                if (IsPolarizedMeshColumn(binding.Path)) column.IsVisible = mesh && bloch;
                if (binding.Path?.StartsWith("BlochReview.", StringComparison.Ordinal) == true)
                    column.IsVisible = bloch && samples.Length > 0;
                if (binding.Path?.StartsWith("Polarized.", StringComparison.Ordinal) == true)
                    column.IsVisible = samples.Any(s => s.Polarized != null);
            }
        _previewTable.ItemsSource = !orders && !reviewed && samples.All(s => s.Resolved) ? samples : samples.Select(s => new
        {
            s.Wavelength,
            Polarized = s.Resolved ? s.Polarized : null,
            s.OriginalSample().BlochReview,
            Method = !s.Resolved ? NanoSpectrum.UnresolvedLabel(s) :
                s.OrderReview is { } o ? $"{RcwaLabel} {RcwaOrder(o.HighOrder)}" :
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
            OrderP = s.OrderReview?.PPowerChange,
            OrderS = s.OrderReview?.SPowerChange,
            LowT = s.OrderReview?.Low.Transmission,
            MiddleT = s.OrderReview?.Middle.Transmission,
            HighT = s.OrderReview?.High.Transmission,
            LowR = s.OrderReview?.Low.Reflection,
            MiddleR = s.OrderReview?.Middle.Reflection,
            HighR = s.OrderReview?.High.Reflection,
            DirectT = s.OrderReview?.Direct?.Transmission,
            DirectR = s.OrderReview?.Direct?.Reflection,
            DirectChange = s.OrderReview?.DirectPowerChange,
            MeshCheck = s.MeshReview == null ? "" : s.Cutoff != null ? Text("截止区") :
                s.Resolved ? Text("通过") : NanoSpectrum.UnresolvedLabel(s)
        }).ToArray();
        UpdateAngleData(status, keepWavelength);
        if (!_inGrating) Report(status, ModeLabel);
    }
}
