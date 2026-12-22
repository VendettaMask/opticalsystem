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

    private static string IconFor(string key) => key switch
    {
        "new" => "file-new",
        "open" => "file-open",
        "save" => "file-save",
        "undo" => "action-undo",
        "redo" => "action-redo",
        "array" => "grid-3x3",
        "boolean" => "blend",
        "materials" => "materials-library",
        "base" => "layers",
        "source" => "source-analysis",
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

        Button Add(string icon, string label, Action? action, string? reason = null)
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
                button.Click += (_, _) => action();
            }
            commands.Add(button);
            return button;
        }
        void Files()
        {
            Add("new", "新建", () => { ShowGrating(false); Commit(_scene.WithStructures([]) with { Name = "自定义结构", AutoMesh = true }, -1); });
            Add("open", "打开", async () => { if (_inGrating) await PickFileAsync("open"); else await SceneFileAsync(true); });
            Add("save", "保存", async () => { if (_inGrating) await PickFileAsync("save"); else await SceneFileAsync(false); });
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
            var menu = new MenuFlyout();
            foreach (var model in MicroOpticsExamples.Structures())
            {
                if (model.Id is "pillars" or "plate") menu.Items.Add(new Separator());
                var item = new MenuItem
                {
                    Name = "nano-example-" + model.Id,
                    Header = Text(model.Scene.Name),
                    Icon = DropDownIcons.Create("optical-examples")
                };
                BindLanguage(item, () => item.Header = Text(model.Scene.Name));
                item.Click += (_, _) =>
                {
                    if (_inGrating) ShowGrating(false);
                    var scene = model.Scene;
                    foreach (var view in _views) view.Fit();
                    _collapsed.Remove("root");
                    _collapsed.Remove("structures");
                    RestorePanel("tree");
                    RestorePanel("properties");
                    SelectOutput(0);
                    Commit(scene, scene.Structures.Length == 0 ? -1 : 0);
                    SetToolPage("仿真");
                };
                menu.Items.Add(item);
            }
            button.Flyout = menu;
            commands.Add(button);
        }
        void Simulation()
        {
            Add("region", "仿真区域", () => Node("region"));
            Add("mesh", "网格", () => Node("mesh"));
            _rcwaButton = Add("rcwa", "RCWA", () => RunSpectrum(NanoSolver.Rcwa));
            _fdtdButton = Add("solver", "FDTD", () => RunSpectrum(NanoSolver.Fdtd));
            ToolTip.SetTip(_rcwaButton, Text("切换到 RCWA 并计算光谱。在仿真区域设置傅里叶阶数。"));
            ToolTip.SetTip(_fdtdButton, Text("在仿真区域选择逐波长 Bloch FDTD 或宽带脉冲，在网格中设置间距。"));
        }
        void RunTools()
        {
            var run = Add("run", "运行", () => RunSpectrum());
            ToolTip.SetTip(run, Text("应用当前属性并计算透射和反射光谱"));
            if (title == "仿真")
            {
                _stopSpectrum = Add("stop", "停止", () => _spectrumCancellation?.Cancel());
                _stopSpectrum.IsEnabled = false;
            }
        }
        void Scan()
        {
            Add("scan", "参数扫描", () =>
            {
                ShowGrating(true);
                _gratingTabs.SelectedIndex = 1;
            });
        }
        switch (title)
        {
            case "建模":
                Files(); Separator();
                Add("box", "长方体", () => AddObject(NanoShape.Box));
                Add("cylinder", "圆柱", () => AddObject(NanoShape.Cylinder));
                Add("array", "阵列", () =>
                {
                    if (_object < 0 || _object >= _scene.Structures.Length) AddObject(NanoShape.Cylinder, true);
                    else
                    {
                        Node("object");
                        _fields["nx"].Focus(); _fields["nx"].SelectAll();
                    }
                });
                Add("boolean", "布尔运算", null); Separator();
                Add("materials", "材料库", () => Node("materials"));
                Add("source", "平面波", () => Node("source"));
                Add("region", "仿真区域", () => Node("region"));
                Add("monitor", "监视器", () => Node("monitor")); Separator();
                RunTools(); Scan(); break;
            case "文件":
                Files(); Separator();
                References();
                Add("source", "光栅设计与仿真", Grating);
                Separator();
                Add("undo", "撤销", () => Step(false)); Add("redo", "重做", () => Step(true)); break;
            case "材料":
                Add("materials", "材料库", () => Node("materials"));
                Add("base", "基底", () => Node("base")); break;
            case "光源": Add("source", "平面波", () => Node("source")); break;
            case "仿真": References(); Separator(); Simulation(); Separator(); RunTools(); break;
            case "监视器":
                Add("transmission", "透射率", () => Node("transmission"));
                Add("reflection", "反射率", () => Node("reflection"));
                Add("monitor", "角度探测", () => Node("monitor"));
                Add("field", "电场", () => Node("field")); break;
            case "分析":
                Add("array", "结构视图", () => { ShowGrating(false); SelectView(0); });
                Add("source", "光栅设计与仿真", Grating);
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

    private void ToggleOverlay(string key)
    {
        if (_inGrating) ShowGrating(false);
        SelectView(0);
        var view = _views[0];
        if (key == "source") view.ShowIllumination = !view.ShowIllumination;
        else if (key == "monitor") view.ShowMonitor = !view.ShowMonitor;
        else view.ShowRegion = !view.ShowRegion;
        view.InvalidateVisual();
    }

    private void AddObject(NanoShape shape, bool array = false)
    {
        var obj = NanoStructure.Pillars with
        {
            Shape = shape,
            Name = Text(array ? "纳米柱阵列" : shape == NanoShape.Box ? "长方体" : "圆柱") + $" {_scene.Structures.Length + 1}",
            CountX = array ? 7 : 1,
            CountY = array ? 7 : 1,
            X = _scene.Structures.Length == 0 ? 0 : _scene.BaseX * .46
        };
        TryChange(() => Commit(_scene.WithStructures([.. _scene.Structures, obj]), _scene.Structures.Length));
    }

    private void Commit(NanoScene next, int id, bool track = true)
    {
        next.Validate();
        if (track) { _history.Push(_scene); _redo.Clear(); }
        _scene = next;
        UpdateStudioTitle();
        SelectNode(id >= 0 ? "object" : "base", id);
        SelectView(0);
        StartSpectrum();
    }

    private void Step(bool redo)
    {
        if (_inGrating) return;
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

    private async Task SceneFileAsync(bool open)
    {
        var type = new FilePickerFileType("Micro optics JSON") { Patterns = ["*.json"] };
        try
        {
            var before = _scene;
            if (open)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = Text("打开设计"), AllowMultiple = false, FileTypeFilter = [type] });
                if (files.Count == 0 || _closed) return;
                var data = await NanoSceneFile.LoadAsync(files[0].Path.LocalPath);
                if (!_closed && ReferenceEquals(_scene, before)) Commit(data, data.Structures.Length - 1);
            }
            else
            {
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                { Title = Text("保存设计"), DefaultExtension = "json", FileTypeChoices = [type], SuggestedFileName = "array.micro.json" });
                if (file == null || _closed) return;
                await NanoSceneFile.SaveAsync(file.Path.LocalPath, before);
                if (!_closed) Report(Text("已保存") + "  " + file.Name);
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { if (!_closed) Report(e.Message); }
    }
}
