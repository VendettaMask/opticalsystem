using Avalonia.Controls;
using Avalonia.Threading;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class MicroOpticsWindow
{
    private Func<NanoScene>? _readInspector;
    private NanoFieldSlice? _finiteField;
    private CancellationTokenSource? _spectrumCancellation;
    private long _runGeneration;
    private bool IsRunning => _spectrumCancellation != null;
    private readonly List<Button> _modelCommands = [];
    private readonly List<Button> _stopCommands = [];
    private readonly Button _footerStop = new() { Name = "nano-footer-stop", IsVisible = false };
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
                string method = !_scene.UsesBloch ? "FDTD" :
                    _scene.BlochBand == null && _scene.Precision == null && !_scene.SubpixelInterfaces
                        ? "Bloch FDTD · Lorentz" : "Bloch FDTD";
                string clock = _scene.GaussianWidthFs.HasValue
                    ? $"σ {mesh.GaussianWidthFs:G5} fs +  " + Text("光源结束后 (fs)") + $" {_scene.TimeWindowFs:G5}"
                    : $"{_scene.TimeWindowFs:G5} fs";
                return $"{method} · {mode} Z {step} nm · {clock}" +
                    (_scene.SubpixelInterfaces ? " · " + Text("亚网格材料边界") : "") +
                    (mesh.Limited ? " · " + Text("受计算量限制，未达到目标间距。") : "");
            }
            catch (InvalidDataException) { return "FDTD"; } // The calculation reports the full diagnostic.
        }
    }
    private string ModeLabel => _scene.Finite is { } d
        ? $"FDTD · {Text("有限器件")} · " +
            (d.AdditionalSources is { } extra ? $"{Text("光源")} × {extra.Length + 1} · " : $"{d.Dipole.Axis} · {_scene.Wavelength:G6} nm · ") +
            (d.VerifyMesh ? $"Δ {_scene.MeshStep:G6} → {_scene.MeshStep / 2:G6} nm" : $"Δ {_scene.MeshStep:G6} nm")
        : _scene.Precision is { } local
        ? $"{SolverLabel} · {Text("局部精度核验")} · θ {_scene.IncidenceDegrees:G6}°  φ {_scene.AzimuthDegrees:G6}° · {local.FirstNm}–{local.LastNm} nm · Δλ {local.StepNm} nm"
        : _scene.Solver == NanoSolver.Fdtd && _scene.BlochBand is { } band
        ? $"{SolverLabel} · θ {_scene.IncidenceDegrees:G6}°  φ {_scene.AzimuthDegrees:G6}° · {band.FirstNm}–{band.LastNm} nm"
        : SolverLabel + " · " + (_scene.IncidenceDegrees == 0
        ? Text("XY 周期 · 正入射 · 450–750 nm")
        : $"XY · θ {_scene.IncidenceDegrees:G6}°  φ {_scene.AzimuthDegrees:G6}° · 450–750 nm");
    private string _spectrumStatus = "就绪";
    internal Task SpectrumCalculation { get; private set; } = Task.CompletedTask;

    private void RunSpectrum()
    {
        if (IsRunning || _closed) return;
        if (_inGrating) ShowGrating(false);
        if (_resultPage != 3) SelectOutput(0);
        ApplyEdits(run: true);
    }

    private void ApplyEdits(NanoSolver? solver = null, bool run = false)
    {
        if (IsRunning || _closed) return;
        try
        {
            var next = _readInspector?.Invoke() ?? _scene;
            if (solver.HasValue) next = next with { Solver = solver.Value };
            next.Validate();
            bool detector = _selection is "transmission" or "reflection" or "monitor";
            if (detector) SelectOutput(3);
            bool reuse = _spectrum.Data.Count > 0 &&
                (next with
                {
                    TransmittedDetector = _scene.TransmittedDetector,
                    ReflectedDetector = _scene.ReflectedDetector,
                    Wavelength = _scene.Wavelength
                }) == _scene && !solver.HasValue && (detector || _selection == "source");
            bool changed = (next with { Structures = _scene.Structures }) != _scene ||
                !next.Structures.SequenceEqual(_scene.Structures);
            if (changed)
            {
                _history.Push(_scene);
                _redo.Clear();
                _scene = next;
                SelectNode(_selection, _object);
            }
            if (run)
            {
                if (_scene.Solver == NanoSolver.Fdtd) NanoSpectrumSolver.PlanMesh(_scene);
                StartSpectrum();
            }
            else if (reuse)
                PublishSpectrum(_spectrum.Data.Select(p => p.WithDetectors(_scene)).ToArray(), _spectrumStatus,
                    keepWavelength: detector);
            else if (changed) ResetSpectrum("参数已修改，请点击运行。");
            if (_selection == "field" && CanShowField) SelectView(1);
        }
        catch (InvalidDataException e)
        {
            ResetSpectrum("请检查对象属性后重新运行。");
            Report(FiniteError(e.Message));
        }
    }

    private void ResetSpectrum(string status = "尚未运行。点击“运行”计算光谱。")
    {
        UpdateRunControls();
        PublishSpectrum([], _scene.Finite != null ? "尚未运行。点击“运行”计算有限器件的场分布。" : status);
    }

    private void UpdateRunControls()
    {
        UpdateFdtdExport();
        // Keep navigation and camera controls available, including when stopping.
        _editor.IsEnabled = _applyHost.IsEnabled = !IsRunning;
        foreach (var command in _modelCommands) command.IsEnabled = !IsRunning;
        bool finite = _scene.Finite != null;
        foreach (var command in _periodicCommands) command.IsVisible = !finite;
        foreach (var command in _finiteCommands) command.IsVisible = finite;
        _finiteMode.Classes.Set("accent", finite);
        _periodicMode.Classes.Set("accent", !finite);
        _rcwaButton.IsEnabled = !IsRunning && !finite;
        foreach (var stop in _stopCommands)
            stop.IsEnabled = _spectrumCancellation is { IsCancellationRequested: false };
        _footerStop.IsVisible = IsRunning;
        _pauseFields.IsEnabled = IsRunning && CanShowField;
        if (!IsRunning) _pauseFields.IsChecked = false;
        _fdtdButton.Classes.Set("accent", _scene.Solver == NanoSolver.Fdtd);
        _rcwaButton.Classes.Set("accent", _scene.Solver == NanoSolver.Rcwa);
        if (!_inGrating) _modeInfo.Text = ModeLabel;
    }

    private void StopSpectrum()
    {
        if (_spectrumCancellation is not { IsCancellationRequested: false } cancellation) return;
        cancellation.Cancel();
        UpdateRunControls();
        Report("正在停止，请等待仿真退出…");
    }

    private void StartSpectrum()
    {
        var cancellation = new CancellationTokenSource();
        _spectrumCancellation = cancellation;
        _runGeneration++;
        UpdateRunControls();
        PublishSpectrum([], _scene.Finite == null ? "正在计算光谱…" : "正在计算电磁场…");
        if (CanShowField) SelectView(1);
        SpectrumCalculation = CalculateSpectrumAsync(_scene, cancellation);
    }

    // Only the latest complete time frame is useful to the UI. Never
    // queue an unbounded list of pixel arrays behind a busy dispatcher.
    private sealed class FieldPreview(Action<NanoFieldSlice> present) : IProgress<NanoFieldSlice>
    {
        private NanoFieldSlice? _pending;

        public void Report(NanoFieldSlice frame)
        {
            if (Interlocked.Exchange(ref _pending, frame) == null)
                Dispatcher.UIThread.Post(() =>
                {
                    if (Interlocked.Exchange(ref _pending, null) is { } latest) present(latest);
                }, DispatcherPriority.Background);
        }
    }

    private async Task CalculateSpectrumAsync(NanoScene scene, CancellationTokenSource cancellation)
    {
        // Queued progress can arrive after completion, cancellation or a new run.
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
                _message.Text = scene.Finite == null ? $"{Text("正在计算光谱…")}  {percent}%{detail}" :
                    $"{Text("正在计算电磁场…")}  {percent}% · {p.ElapsedFs:F2} fs";
            });
            var live = CanShowField ? new FieldPreview(frame =>
            {
                if (Current() && !cancellation.IsCancellationRequested && !_inGrating && _pauseFields.IsChecked != true)
                    _fieldPlot.Show(frame, Text("瞬时场"));
            }) : null;
            if (scene.Finite != null)
            {
                var field = await Task.Run(() => NanoFiniteSolver.Calculate(scene, progress, cancellation.Token, live),
                    cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (Current())
                {
                    PublishFinite(field);
                }
                return;
            }
            var samples = await Task.Run(() => NanoSpectrumSolver.Calculate(scene, scene.Solver, scene.FourierOrder,
                progress, cancellation.Token, live), cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (Current()) PublishSpectrum(samples, SpectrumStatus(samples));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (Current()) PublishSpectrum([], scene.Finite == null ? "光谱计算已停止。" : "场计算已停止。");
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or ArithmeticException or NotSupportedException)
        {
            if (Current())
            {
                PublishSpectrum([], scene.Finite == null ? "光谱计算失败，请查看运行日志。" : "场计算失败，请查看运行日志。");
                Report(FiniteError(e.Message));
            }
        }
        finally
        {
            if (ReferenceEquals(_spectrumCancellation, cancellation))
            {
                _spectrumCancellation = null;
                if (!_closed) UpdateRunControls();
            }
            cancellation.Dispose();
        }
    }

    private static bool IsPulseColumn(string? key) =>
        key is "Method" or "PulseT" or "PulseR" or "PulseCheck" or "PulseReason";

    internal static string PulseReason(NanoSpectrumSample sample)
    {
        var reasons = new List<string>();
        void Append(NanoBlochReview? time, string grid)
        {
            if (time == null) return;
            void Reason(NanoTimeIssue flag, string label)
            {
                bool p = (time.P.Issues & flag) != 0, s = (time.S.Issues & flag) != 0;
                if (p || s) reasons.Add(grid + (p && s ? "p/s " : p ? "p " : "s ") + Text(label));
            }
            Reason(NanoTimeIssue.IncidentMismatch, "空场通量差超限");
            Reason(NanoTimeIssue.FieldDrift, "复场变化超限");
            Reason(NanoTimeIssue.OrderDrift, "级次功率变化超限");
            Reason(NanoTimeIssue.NegativePower, "级次功率为负");
            Reason(NanoTimeIssue.ExcessPower, "总功率超限");
            Reason(NanoTimeIssue.InsufficientWindows, "连续稳定时窗不足");
        }
        if (sample.MeshReview is { } mesh)
        {
            Append(mesh.Coarse.BlochReview, Text("粗网格") + " ");
            Append(mesh.Fine.BlochReview, Text("细网格") + " ");
        }
        else Append(sample.OriginalSample().BlochReview, "");
        return string.Join(" · ", reasons);
    }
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
            int verified = samples.Count(s => s.Resolved);
            int cutoff = samples.Count(s => s.Cutoff != null);
            var message = string.Format(Text("双网格 {0} → {1} nm，通过 {2}/{3} 点。详情见数据表。"),
                mesh.CoarseStepNm.ToString("G5"), mesh.FineStepNm.ToString("G5"), verified, samples.Length);
            if (cutoff == 0) return message;
            return message + " " +
                Text("截止附近未能核验，相关波长留空。原始 FDTD 功率见数据表。");
        }
        if (samples.Any(s => s.RcwaCutoffUnresolved))
            return Text("RCWA 截止点未能核验，相关波长留空。");
        if (samples.Any(s => s.RcwaPowerInvalid)) return Text("RCWA 功率校验未通过的波长留空。");
        if (_scene.Solver == NanoSolver.Fdtd)
        {
            int cutoff = samples.Count(s => s.Cutoff != null);
            int passed = samples.Count(s => s.Resolved);
            var summary = string.Format(Text("单网格 FDTD，显示 {0}/{1} 点。尚未核验网格收敛。"), passed, samples.Length);
            if (cutoff > 0) summary += " " + Text("截止附近未能核验，相关波长留空。原始 FDTD 功率见数据表。");
            if (passed + cutoff < samples.Length)
                summary += " " + Text("留空的波长未通过检查。请延长采样时间或细化网格。");
            return summary;
        }
        if (samples.Any(s => !s.Resolved)) return "留空的波长未通过检查。请延长采样时间或细化网格。";
        return samples.Length == NanoSpectrumSolver.Count ? "光谱计算完成，共 301 个波长点。" :
            string.Format(Text("光谱计算完成，共 {0} 个波长点。"), samples.Length);
    }

    private static string MeshStatus(NanoFieldSlice field) => field.FieldMesh is { } mesh
        ? $"{Text(mesh.Passed ? "复场双网格通过" : "复场双网格未通过")} · {mesh.CoarseNm:G5} → {mesh.FineNm:G5} nm · Δ∞ {mesh.RelativeDifference?.ToString("P3") ?? "—"}"
        : Text("场记录完成。未核验网格收敛。");

    private void PublishFinite(NanoFieldSlice field)
    {
        _finiteField = field;
        _spectrumStatus = MeshStatus(field);
        if (field.ContinuousWave?.Eigen is { } eigen)
            _spectrumStatus = $"{Text(eigen.Converged ? "本征频率已收敛" : "本征频率未收敛")} · {eigen.Steps}   f {eigen.Frequency:G7} µm⁻¹   |Δf| {eigen.LastChange:G4} µm⁻¹   " + _spectrumStatus;
        if (field.ContinuousWave is { } cw)
            _spectrumStatus += $"   BiCGSTAB(L) · {cw.Iterations}   εᵣ {Scene.Finite!.SolveCw!.Permittivity:G6}   ‖r‖/‖b‖ {cw.RelativeResidual:G4}";
        if (field.Radiation is { } r)
        {
            _spectrumStatus += $"   Φ {r.Flux:G7}   F ({r.ForceX:G5}, {r.ForceY:G5}, {r.ForceZ:G5})";
            if (r.Ldos is double density) _spectrumStatus += $"   LDOS {density:G6}";
            if (r.Energy is { } energy)
                _spectrumStatus += $"   Ue {energy.Electric:G6}   Um {energy.Magnetic:G6}   U {energy.Total:G6}";
            _spectrumStatus += $"   |Ex| {r.FarField[0].Magnitude:G6}";
            if (r.Modes != null)
                foreach (var mode in r.Modes)
                    _spectrumStatus += $"   {mode.Polarization} |α±| {mode.Forward.Magnitude:G5} / {mode.Backward.Magnitude:G5}";
        }
        SetMaps(field.AllFields().Select(f => (f, Text("频域场"))), _spectrumStatus);
        SelectOutput(field.Trace == null ? 2 : 4);
        Report(_spectrumStatus, ModeLabel);
        UpdateFdtdExport();
        BuildTree();
    }

    private void PublishSpectrum(NanoSpectrumSample[] samples, string status, bool keepWavelength = false)
    {
        _spectrumStatus = status;
        _finiteField = null;
        SetMaps(samples.Where(s => s.Field != null).SelectMany(s => s.Field!.AllFields().Select(f =>
            (f, s.Resolved ? Text("频域场") : Text("原始场") + " · " + NanoSpectrum.UnresolvedLabel(s)))), status);
        SelectView(_activeView);
        BuildTree();
        _spectrum.ShowSpectrum(samples, _scene.Wavelength, status);
        UpdateFdtdExport();
        _expandedSpectrum.ShowSpectrum(samples, _scene.Wavelength, status);
        bool mesh = samples.Any(s => s.MeshReview != null);
        var firstReview = samples.FirstOrDefault(s => s.OrderReview != null)?.OrderReview;
        bool orders = firstReview != null;
        bool rcwaGap = samples.Any(s => s.RcwaCutoffUnresolved || s.RcwaPowerInvalid);
        bool bloch = _scene.Solver == NanoSolver.Fdtd && _scene.UsesBloch;
        bool fdtd = _scene.Solver == NanoSolver.Fdtd;
        bool reviewed = mesh || fdtd && samples.Any(s => !s.Resolved);
        bool showReason = bloch && samples.Any(s => !(s.MeshReview?.TimeStable ?? s.OriginalSample().Resolved));
        foreach (var column in _previewTable.Columns.OfType<DataGridTextColumn>())
            if (column.Binding is Avalonia.Data.Binding binding)
            {
                if (binding.Path == "PulseReason") column.IsVisible = showReason;
                else if (IsPulseColumn(binding.Path)) column.IsVisible = reviewed || ((orders || rcwaGap) && binding.Path == "Method");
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
                bloch ? "Bloch FDTD" : _scene.Solver == NanoSolver.Fdtd ? "FDTD" : "RCWA",
            Transmission = s.Resolved ? s.Transmission : (double?)null,
            Reflection = s.Resolved ? s.Reflection : (double?)null,
            DetectedTransmission = s.Resolved ? s.DetectedTransmission : (double?)null,
            DetectedReflection = s.Resolved ? s.DetectedReflection : (double?)null,
            PowerBalance = s.Resolved ? s.PowerBalance : (double?)null,
            PulseT = fdtd ? s.OriginalSample().Transmission : (double?)null,
            PulseR = fdtd ? s.OriginalSample().Reflection : (double?)null,
            PulseReason = showReason ? PulseReason(s) : "",
            PulseCheck = s.OriginalSample().BlochReview is { } timing && timing.P.Stable != timing.S.Stable
                ? (timing.P.Stable ? "s " : "p ") + Text("未收敛") :
                !fdtd ? "" :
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
        if (_scene.Finite != null || _resultPage == 4 || _outputTabs.Children.Count < 4) SelectOutput(_scene.Finite != null ? 2 : 0);
        if (!_inGrating) Report(status, ModeLabel);
    }
}
