using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class MicroOpticsWindow
{
    private static readonly string[] ToolPages =
        ["文件", "建模", "材料", "光源", "仿真", "监视器", "分析", "优化", "视图", "帮助"];
    private readonly TabControl _ribbon = new();
    private readonly List<Button> _periodicCommands = [], _finiteCommands = [];
    private Button _finiteMode = null!, _periodicMode = null!;

    private static string IconFor(string key) => key switch
    {
        "new" => "file-new",
        "open" => "file-open",
        "save" or "save-model" => "file-save",
        "undo" => "action-undo",
        "redo" => "action-redo",
        "array" => "grid-3x3",
        "boolean" => "blend",
        "prism" or "voxels" => "box",
        "ellipsoid" or "cone" or "wedge" => "cylinder",
        "materials" => "materials-library",
        "base" => "layers",
        "source" or "dipole" => "source-analysis",
        "finite" => "box",
        "periodic" => "grid-3x3",
        "region" => "square-dashed",
        "monitor" => "detector-view",
        "solver" or "rcwa" => "activity",
        "mesh" => "grid-2x2",
        "run" => "action-run",
        "stop" => "action-stop",
        "scan" => "sliders-horizontal",
        "chart" => "coating-spectrum",
        "field-map" => "wavefront-map",
        "transmission" => "material-transmission",
        "reflection" => "chart-line",
        "field" => "zap",
        "tree" => "list-tree",
        "properties" => "panel-right",
        "results" => "panel-bottom",
        "pin" => "action-pin",
        "close" => "x",
        "right" => "chevron-right",
        "down" => "chevron-down",
        _ => key
    };

    private Control BuildStudioRibbon()
    {
        var tabs = ToolPages.Select((title, i) =>
        {
            var tab = MainWindow.RibbonTab(title, BuildToolPage(title));
            tab.Name = "nano-menu-" + i;
            return tab;
        }).ToArray();
        _ribbon.ItemsSource = tabs;
        _ribbon.SelectedIndex = Array.IndexOf(ToolPages, "建模");
        _ribbon.SelectionChanged += (_, e) =>
        {
            if (e.Source == _ribbon && _inGrating && _ribbon.SelectedIndex == 1)
                ShowGrating(false);
        };
        return MainWindow.BuildRibbonFrame(_ribbon);
    }

    private void SetToolPage(string title) => _ribbon.SelectedIndex = Array.IndexOf(ToolPages, title);

    private Control BuildToolPage(string title)
    {
        var groups = new List<Control>();
        var commands = new List<Control>();
        void Separator(bool divide = true)
        {
            if (commands.Count == 0) return;
            groups.Add(MainWindow.RibbonGroup(AutomationProperties.GetName(commands[0]) ?? title, divide, commands.ToArray()));
            commands.Clear();
        }

        Button Add(string icon, string label, Action? action, string? reason = null, bool lockDuringRun = false)
        {
            string glyph = label switch
            {
                "光栅设计与仿真" => "analysis-wavefront",
                "结构视图" => "layout-3d",
                "数据表" => "table",
                "操作说明" => "user-guide",
                "优化" => "optimization-adjust",
                _ => IconFor(icon)
            };
            var button = MainWindow.CreateRibbonCommand("nano-tool-" + icon, glyph, Text(label));
            button.Name = "nano-tool-" + icon;
            if (action == null)
            {
                ControlAvailability.Set(button, false, Text(reason ?? "该功能尚未接入。"));
                button.Classes.Add("mode-unavailable");
            }
            else
            {
                ToolTip.SetTip(button, Text(label));
                if (lockDuringRun) _modelCommands.Add(button);
                button.Click += (_, _) => { if (button.IsEnabled) action(); };
            }
            if (icon is "dipole" or "boolean" or "prism" or "ellipsoid" or "voxels" or "cone" or "wedge") _finiteCommands.Add(button);
            if (label is "平面波" or "光谱分析" or "透射率" or "反射率" or "角度探测" or "数据表" or "参数扫描")
                _periodicCommands.Add(button);
            commands.Add(button);
            return button;
        }
        void Files()
        {
            Add("new", "新建", () => { ShowGrating(false); Commit(_scene.WithStructures([]) with { Name = "自定义结构", AutoMesh = _scene.Finite == null }, -1); }, lockDuringRun: true);
            Add("open", "打开", async () => { if (_inGrating) await PickFileAsync("open"); else await SceneFileAsync(true); }, lockDuringRun: true);
            Add("save", "保存", async () => { if (_inGrating) await PickFileAsync("save"); else await SceneFileAsync(false); });
            if (title == "文件") Add("save-model", "仅保存模型", async () =>
            {
                if (_inGrating) await PickFileAsync("save");
                else await SceneFileAsync(false, true);
            });
        }
        void Node(string which)
        {
            if (_inGrating) ShowGrating(false);
            SelectView(0);
            RestorePanel("properties");
            SelectNode(which, _object);
        }
        void Grating() { ShowGrating(true); }
        void References()
        {
            var button = MainWindow.CreateRibbonCommand("nano-tool-examples", "optical-examples", Text("参考模型"), true);
            button.Name = "nano-tool-examples";
            _modelCommands.Add(button);
            var menu = new MenuFlyout();
            foreach (var model in MicroOpticsExamples.Structures().Append(MicroOpticsExamples.FiniteDipole())
                .Append(MicroOpticsExamples.FiniteBoolean()).Append(MicroOpticsExamples.FiniteMixed())
                .Append(MicroOpticsExamples.FiniteRadiation()).Append(MicroOpticsExamples.FiniteCw())
                .Append(MicroOpticsExamples.FiniteModes()).Append(MicroOpticsExamples.FiniteMedia()))
            {
                if (model.Id is "pillars" or "plate" or "finite-dipole") menu.Items.Add(new Separator());
                var item = new MenuItem
                {
                    Name = "nano-example-" + model.Id,
                    Header = Text(model.Scene.Name),
                    Icon = DropDownIcons.Create("optical-examples")
                };
                BindLanguage(item, () => item.Header = Text(model.Scene.Name));
                item.Click += (_, _) =>
                {
                    if (IsRunning) return;
                    if (_inGrating) ShowGrating(false);
                    _sourceIndex = _monitorIndex = 0;
                    var scene = model.Scene;
                    foreach (var view in _views) view.Fit();
                    _collapsed.Remove("root");
                    _collapsed.Remove("structures");
                    RestorePanel("tree");
                    RestorePanel("properties");
                    SelectOutput(0);
                    Commit(scene, scene.Structures.Length == 0 ? -1 : 0);
                    if (scene.Finite != null) SelectNode("region", _object);
                    SetToolPage("仿真");
                };
                menu.Items.Add(item);
            }
            button.Flyout = menu;
            commands.Add(button);
        }
        void Source()
        {
            Add("source", "平面波", () => Node("source"));
            Add("dipole", "源分布", () => Node("source"));
        }
        void Simulation()
        {
            _periodicMode = Add("periodic", "周期单元", () => SetFiniteMode(false), lockDuringRun: true);
            _finiteMode = Add("finite", "有限器件", () => SetFiniteMode(true), lockDuringRun: true);
            Separator();
            Add("region", "仿真区域", () => Node("region"));
            Add("mesh", "网格", () => Node("mesh"));
            _rcwaButton = Add("rcwa", "RCWA", () => ApplyEdits(NanoSolver.Rcwa), lockDuringRun: true);
            _fdtdButton = Add("solver", "FDTD", () => ApplyEdits(NanoSolver.Fdtd), lockDuringRun: true);
            ToolTip.SetTip(_rcwaButton, Text("选择 RCWA。在仿真区域设置傅里叶阶数，点击运行后计算。"));
            ToolTip.SetTip(_fdtdButton, Text("在仿真区域设置波段，在网格中设置间距。斜入射和亚网格模式逐波长计算。"));
        }
        void RunTools()
        {
            var run = Add("run", "运行", RunSpectrum, lockDuringRun: true);
            ToolTip.SetTip(run, Text("应用当前属性并运行仿真"));
            _stopCommands.Add(Add("stop", "停止", StopSpectrum));
        }
        void Scan()
        {
            Add("scan", "参数扫描", () =>
            {
                ShowGrating(true);
                _gratingTabs.SelectedIndex = 1;
            }, lockDuringRun: true);
        }
        switch (title)
        {
            case "建模":
                Files(); Separator();
                Add("box", "长方体", () => AddObject(NanoShape.Box), lockDuringRun: true);
                Add("cylinder", "圆柱", () => AddObject(NanoShape.Cylinder), lockDuringRun: true);
                Add("array", "阵列", () =>
                {
                    if (_object < 0 || _object >= _scene.Structures.Length) AddObject(NanoShape.Cylinder, true);
                    else
                    {
                        Node("object");
                        _fields["nx"].Focus(); _fields["nx"].SelectAll();
                    }
                }, lockDuringRun: true);
                Add("prism", "多边形棱柱", () => AddObject(NanoShape.Prism), lockDuringRun: true);
                Add("ellipsoid", "椭球", () => AddObject(NanoShape.Ellipsoid), lockDuringRun: true);
                Add("voxels", "三维体素", () => AddObject(NanoShape.Voxels), lockDuringRun: true);
                Add("cone", "圆台", () => AddObject(NanoShape.Cone), lockDuringRun: true);
                Add("wedge", "扇形柱", () => AddObject(NanoShape.Wedge), lockDuringRun: true);
                Add("boolean", "布尔运算", () =>
                {
                    if (_scene.Structures.Length == 0) { Report("请先添加结构。", ModeLabel); return; }
                    _object = Math.Clamp(_object, 0, _scene.Structures.Length - 1);
                    Node("object");
                    if (_operationChoice != null) _operationChoice.IsDropDownOpen = true;
                }, lockDuringRun: true);
                Separator();
                Add("materials", "材料库", () => Node("materials"));
                Source();
                Add("region", "仿真区域", () => Node("region"));
                Add("monitor", "监视器", () => Node(_scene.Finite == null ? "monitor" : "field")); Separator();
                RunTools(); Scan(); break;
            case "文件":
                Files();
                commands.Add(BuildFdtdExport());
                Separator();
                References();
                Add("source", "光栅设计与仿真", Grating, lockDuringRun: true);
                Separator();
                Add("undo", "撤销", () => Step(false), lockDuringRun: true); Add("redo", "重做", () => Step(true), lockDuringRun: true); break;
            case "材料":
                Add("materials", "材料库", () => Node("materials"));
                Add("base", "基底", () => Node("base")); break;
            case "光源": Source(); break;
            case "仿真": References(); Separator(); Simulation(); Separator(); RunTools(); break;
            case "监视器":
                Add("transmission", "透射率", () => Node("transmission"));
                Add("reflection", "反射率", () => Node("reflection"));
                Add("monitor", "角度探测", () => Node("monitor"));
                Add("field", "场监视器", () => Node("field")); break;
            case "分析":
                Add("array", "结构视图", () => { ShowGrating(false); SelectView(0); });
                Add("source", "光栅设计与仿真", Grating, lockDuringRun: true);
                Scan();
                Add("chart", "光谱分析", () => { ShowGrating(false); SelectOutput(0); });
                Add("monitor", "角度探测", () => { ShowGrating(false); SelectOutput(3); });
                Add("mesh", "数据表", () => { ShowGrating(false); SelectOutput(1); }); break;
            case "优化": Scan(); Add("solver", "优化", null); break;
            case "视图":
                Add("box", "结构视图", () => { ShowGrating(false); SelectView(0); foreach (var v in _views) v.Fit(); });
                foreach (var (key, name) in new[] { ("tree", "模型树"), ("properties", "对象属性"), ("results", "结果") })
                    Add(key, name, () => { ShowGrating(false); RestorePanel(key); });
                Add("region", "仿真区域", () => ToggleOverlay("region"));
                Add("monitor", "监视器", () => ToggleOverlay("monitor"));
                Add("source", "光源", () => ToggleOverlay("source")); break;
            case "帮助":
                Add("chart", "操作说明", () =>
                {
                    ShowGrating(false);
                    Report("左键旋转，滚轮缩放，双击复位。运行可计算光谱，光栅计算在分析页。");
                    SelectOutput(2);
                });
                break;
        }
        Separator(false);
        var page = MainWindow.BuildRibbonPage(groups.ToArray());
        EnableHorizontalWheel(page);
        return page;
    }

    private void SetFiniteMode(bool finite)
    {
        if (IsRunning || _closed) return;
        if (_inGrating) ShowGrating(false);
        if (finite != (_scene.Finite != null))
        {
            var m = _scene;
            if (finite)
            {
                var pml = m.Pml ?? new NanoPmlOptions(16 * m.MeshStep);
                double x = m.BaseX / 2, y = m.BaseY / 2, z = m.Thickness;
                foreach (var item in m.Structures)
                {
                    x = Math.Max(x, Math.Abs(item.X) + .5 * (item.SizeX + (item.CountX - 1) * item.PitchX));
                    y = Math.Max(y, Math.Abs(item.Y) + .5 * (item.SizeY + (item.CountY - 1) * item.PitchY));
                    z = Math.Max(z, Math.Abs(item.Z) + item.Height / 2);
                }
                double Size(double half) => Math.Min(1e9, 2 * (half + Math.Max(m.Margin, m.MeshStep) + pml.ThicknessNm));
                double nm = Math.Clamp(m.Wavelength, 450, 750);
                var monitor = m.FieldMonitor ?? new NanoFieldMonitor(NanoFieldPlane.XZ, 0, NanoFieldComponent.Ex, nm);
                m = m with
                {
                    Solver = NanoSolver.Fdtd, Precision = null, BlochBand = null, CheckMesh = false,
                    AutoMesh = false, SubpixelInterfaces = false, IncidenceDegrees = 0, AzimuthDegrees = 0,
                    Wavelength = nm, FieldMonitor = monitor with { IsS = false }, Pml = pml,
                    AdditionalMonitors = m.AdditionalMonitors?.Select(f => f with { IsS = false }).ToArray(),
                    Finite = new(Size(x), Size(y), Size(Math.Max(z, m.SourceZ)), true,
                        new(NanoFieldComponent.Ex, 0, 0, m.SourceZ))
                };
            }
            else
            {
                if (m.Structures.Any(o => o.Shape is not (NanoShape.Box or NanoShape.Cylinder) || o.Operation != NanoOperation.Union))
                {
                    Report("棱柱、椭球和布尔运算仅适用于有限器件。", ModeLabel);
                    return;
                }
                m = m with { Finite = null };
            }
            Commit(m, _object);
        }
        SelectView(0);
        RestorePanel("properties");
        SelectNode("region", _object);
    }

    private void ToggleOverlay(string key)
    {
        if (_inGrating) ShowGrating(false);
        SelectView(0);
        foreach (var view in _views)
        {
            if (key == "source") view.ShowIllumination = !view.ShowIllumination;
            else if (key == "monitor") view.ShowMonitor = !view.ShowMonitor;
            else view.ShowRegion = !view.ShowRegion;
            view.InvalidateVisual();
        }
    }

    private void AddObject(NanoShape shape, bool array = false)
    {
        bool finite = _scene.Finite != null;
        string name = array ? "纳米柱阵列" : shape switch
        {
            NanoShape.Box => "长方体", NanoShape.Prism => "多边形棱柱",
            NanoShape.Cone => "圆台", NanoShape.Wedge => "扇形柱",
            NanoShape.Ellipsoid => "椭球", NanoShape.Voxels => "三维体素", _ => "圆柱"
        };
        var obj = NanoStructure.Pillars with
        {
            Shape = shape,
            TopRadius = shape == NanoShape.Cone ? 10 : null,
            WedgeDegrees = shape == NanoShape.Wedge ? 90 : null,
            Name = Text(name) + $" {_scene.Structures.Length + 1}",
            Vertices = shape == NanoShape.Prism ? [new(-30,-24), new(30,-24), new(30,24), new(0,8), new(-30,24)] : null,
            VoxelMask = shape == NanoShape.Voxels ? "110\n010\n\n010\n011" : null,
            CountX = array ? 7 : 1,
            CountY = array ? 7 : 1,
            X = _scene.Structures.Length == 0 ? 0 : _scene.BaseX * .46
        };
        if (finite)
            obj = obj with { X = 0, Z = 20, Radius = 20, Width = 50, Length = 40, Height = 40 };
        TryChange(() => Commit(_scene.WithStructures([.. _scene.Structures, obj]), _scene.Structures.Length));
    }

    private void Commit(NanoScene next, int id, bool track = true)
    {
        if (IsRunning || _closed) return;
        next.Validate();
        if (track) { _history.Push(_scene); _redo.Clear(); }
        _scene = next;
        UpdateStudioTitle();
        SelectNode(id >= 0 ? "object" : next.Finite?.IncludeSubstrate == false ? "region" : "base", id);
        SelectView(0);
        ResetSpectrum();
    }

    private void Step(bool redo)
    {
        if (_inGrating || IsRunning) return;
        var source = redo ? _redo : _history;
        if (!source.TryPop(out var item)) return;
        (redo ? _history : _redo).Push(_scene);
        Commit(item, Math.Min(_object, item.Structures.Length - 1), false);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _inGrating || e.Source is TextBox) return;
        if (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.Z or Key.Y)
        {
            Step(e.Key == Key.Y); e.Handled = true;
        }
    }

    private bool _hasSweep;

    internal NanoProject CaptureProject() =>
        new(_scene, _spectrum.Data.ToArray(), _finiteField, _hasSweep ? Result : null);

    internal void RestoreProject(NanoProject project)
    {
        if (IsRunning || _closed) return;
        _sourceIndex = _monitorIndex = 0;
        Commit(project.Scene, project.Scene.Structures.Length - 1);
        _hasSweep = project.Grating != null;
        if (project.Grating is { } saved) LoadDesign(saved.Design, saved);
        if (project.FiniteField is { } field) PublishFinite(field);
        else if (project.Spectrum.Length > 0)
            PublishSpectrum(project.Spectrum, SpectrumStatus(project.Spectrum));
        if (_recordedMaps.Length != 0) SelectView(1);
    }

    private async Task SceneFileAsync(bool open, bool modelOnly = false)
    {
        var type = new FilePickerFileType("Micro optics JSON") { Patterns = ["*.json"] };
        try
        {
            var before = _scene;
            long generation = _runGeneration;
            if (open)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = Text("打开设计"), AllowMultiple = false, FileTypeFilter = [type] });
                if (files.Count == 0 || _closed) return;
                var data = await NanoSceneFile.LoadProjectAsync(files[0].Path.LocalPath);
                if (!_closed && generation == _runGeneration && ReferenceEquals(_scene, before))
                    RestoreProject(data);
            }
            else
            {
                var snapshot = CaptureProject();
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                { Title = Text("保存设计"), DefaultExtension = "json", FileTypeChoices = [type], SuggestedFileName = "array.micro.json" });
                if (file == null || _closed) return;
                if (modelOnly) await NanoSceneFile.SaveAsync(file.Path.LocalPath, before);
                else await NanoSceneFile.SaveProjectAsync(file.Path.LocalPath, snapshot);
                if (!_closed) Report(Text("已保存") + "  " + file.Name);
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { if (!_closed) Report(e.Message); }
    }
}
