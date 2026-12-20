using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.StrayLight;
using SkiaSharp;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class StrayLightWindow
{
    private readonly Image[] _images = Enumerable.Range(0, 3).Select(i => new Image { Stretch = Stretch.Uniform }).ToArray();
    private readonly TextBox _white = new() { Name = "stray-white", Text = "1", Width = 85 };
    private readonly TextBlock _imageInfo = Info("stray-image-info");
    private readonly CheckBox _all = new() { Content = "叠加全部外界光" };
    private SKBitmap? _reference;
    private string? _referenceName;

    private Control BuildImages()
    {
        var import = new Button { ContentTemplate = LocalIconLabel.Template("file-import-image"), Content = "导入像面参考图", Name = "stray-import" };
        var reset = new Button { ContentTemplate = LocalIconLabel.Template("optical-examples"), Content = "使用测试图" };
        var bar = new WrapPanel();
        foreach (var c in new Control[] { import, reset, new TextBlock { Text = "白点 (W/m²)", VerticalAlignment = VerticalAlignment.Center }, _white, _all })
        {
            c.Margin = new Thickness(0, 0, 9, 6); bar.Children.Add(c);
        }
        import.Click += async (_, _) => await ReadReference();
        reset.Click += (_, _) => { _reference?.Dispose(); _reference = null; _referenceName = null; PresentImages(); };
        _white.TextChanged += (_, _) => PresentImages(); _all.IsCheckedChanged += (_, _) => PresentImages();
        var frames = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 10 };
        var names = new[] { "参考像面", "外界光分布（对数）", "联合成像" };
        for (int i = 0; i < 3; i++)
        {
            var text = new TextBlock { Text = names[i], TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center };
            DockPanel.SetDock(text, Avalonia.Controls.Dock.Top);
            var panel = new DockPanel { Children = { text, _images[i] } };
            Grid.SetColumn(panel, i); frames.Children.Add(panel);
        }
        var note = new TextBlock { Text = "参考图按 sRGB 解码并映射到整个探测面。辐照度按白点线性叠加，结果仅作曝光预览。", TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(bar, Avalonia.Controls.Dock.Top); DockPanel.SetDock(note, Avalonia.Controls.Dock.Bottom); DockPanel.SetDock(_imageInfo, Avalonia.Controls.Dock.Bottom);
        return new DockPanel { Margin = new Thickness(10), Children = { bar, note, _imageInfo, frames } };
    }

    private async Task ReadReference()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("PNG / JPEG / BMP") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp"] }]
            });
            if (files.Count == 0 || _closed) return;
            using var stream = BoundedApplicationFile.OpenRead(files[0].Path.LocalPath, BoundedApplicationFile.MaximumImageDataBytes, "Image");
            using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException(Text("图片无法解码。"));
            if ((long)codec.Info.Width * codec.Info.Height > 20_000_000) throw new InvalidDataException(Text("参考图超过 2000 万像素。"));
            var bitmap = SKBitmap.Decode(codec) ?? throw new InvalidDataException(Text("图片无法解码。"));
            _reference?.Dispose(); _reference = bitmap; _referenceName = files[0].Name; PresentImages();
        }
        catch (Exception ex) { SetStatus(ex.Message); }
    }

    private void ClearFrames()
    {
        foreach (var image in _images)
        {
            var old = image.Source as IDisposable;
            image.Source = null; old?.Dispose();
        }
        _imageInfo.Text = "";
    }
    private void ReleaseImages() { ClearFrames(); _reference?.Dispose(); _reference = null; }

    private void PresentImages()
    {
        if (_closed) return;
        ClearFrames();
        if (Selected is not { } r || Model == null) return;
        if (!double.TryParse(_white.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var white)
            || !(white > 0 && double.IsFinite(white)))
        { _imageInfo.Text = Text("白点须为正数。"); return; }
        var data = _all.IsChecked == true ? r.TotalIrradiance : r.StrayIrradiance;
        var n = Model.Settings.Pixels;
        var peak = data.Max();
        int saturated = 0;
        var buffers = Enumerable.Range(0, 3).Select(_ => new int[n * n]).ToArray();
        static int Pack(byte red, byte green, byte blue) => unchecked((int)0xff000000) | (red << 16) | (green << 8) | blue;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int k = y * n + x;
                var gray = (byte)((x * 8 / n + y * 8 / n) % 2 == 0 ? 62 : 180);
                var c = _reference is { } bitmap ? bitmap.GetPixel((int)((x + .5) * bitmap.Width / n), (int)((y + .5) * bitmap.Height / n))
                    : new SKColor(gray, gray, gray);
                double e = data[(n - 1 - y) * n + x];
                var heat = ScientificColorMaps.ColorFor(ScientificColorMaps.Current, e <= 0 ? 0 : 1 + Math.Log10(e / peak) / 8);
                byte red = LabOutput.Composite(c.Red, e, white), green = LabOutput.Composite(c.Green, e, white), blue = LabOutput.Composite(c.Blue, e, white);
                buffers[0][k] = Pack(c.Red, c.Green, c.Blue); buffers[1][k] = Pack(heat.R, heat.G, heat.B);
                buffers[2][k] = Pack(red, green, blue);
                if (red == 255 || green == 255 || blue == 255) saturated++;
            }
        for (int j = 0; j < 3; j++)
        {
            var output = new WriteableBitmap(new PixelSize(n, n), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (var fb = output.Lock())
                for (int y = 0; y < n; y++) Marshal.Copy(buffers[j], y * n, fb.Address + y * fb.RowBytes, n);
            _images[j].Source = output;
        }
        _imageInfo.Text = (_referenceName ?? Text("内置测试图")) + $"    θ {r.Theta:G5}°  φ {r.Phi:G5}°    " +
            Text("对数色阶范围") + $"  {peak * 1e-8:G4} – {peak:G4} W/m²    " + Text("预览满码像素") + $"  {(double)saturated / (n * n):P2}";
    }

    private async Task Export()
    {
        if (Model is not { } model) return;
        var row = Selected; var rows = Results; var plan = _plan; var index = _format.SelectedIndex;
        try
        {
            if (index is not (2 or 5) && (row == null || plan == null)) throw new InvalidOperationException(Text("请先完成扫描。"));
            if (index == 2 && model.Settings.Finish == Finish.Bare) throw new InvalidOperationException(Text("裸镜组没有可导出的机械结构。"));
            string ext = index switch { 1 => "staropt", 2 => "stl", 3 => "png", 5 => "json", _ => "csv" };
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                SuggestedFileName = $"StrayLight-{index + 1}.{ext}",
                DefaultExtension = ext,
                FileTypeChoices = [new FilePickerFileType(ext.ToUpperInvariant()) { Patterns = ["*." + ext] }]
            });
            if (file == null || _closed || Model != model || row != Selected || _revision != _app.Events.Revision) return;
            var path = file.Path.LocalPath;
            switch (index)
            {
                case 1:
                    var scene = model.Illuminate(row!.Direction, plan!.Irradiance, plan.Rays);
                    scene.TraceSettings = scene.TraceSettings with { MinimumRelativeIntensity = plan.Cutoff, RandomSeed = plan.Seed };
                    await StarOptProjectStore.SaveAsync(new([model.Lens], 0, NonSequentialDocument: scene), path);
                    break;
                case 2: await File.WriteAllBytesAsync(path, LabOutput.Stl(model.Parts)); break;
                case 5: await File.WriteAllTextAsync(path, LabOutput.Calculations(model, _clearance)); break;
                case 6: await File.WriteAllTextAsync(path, ExternalScan.SourcesCsv(rows)); break;
                case 3:
                    if (_images[2].Source is not Bitmap image) throw new InvalidOperationException(Text("请检查白点。"));
                    image.Save(path, PngBitmapEncoderOptions.Default); break;
                case 4:
                    var csv = new StringBuilder("x_mm,y_mm,total_W_m2,stray_W_m2").AppendLine();
                    int n = model.Settings.Pixels;
                    for (int i = 0; i < n * n; i++)
                    {
                        double X(int p) => ((p + .5) / n - .5) * model.SensorWidth;
                        csv.AppendLine(FormattableString.Invariant($"{X(i % n):G17},{X(i / n):G17},{row!.TotalIrradiance[i]:G17},{row.StrayIrradiance[i]:G17}"));
                    }
                    await File.WriteAllTextAsync(path, csv.ToString()); break;
                default: await File.WriteAllTextAsync(path, ExternalScan.Csv(rows)); break;
            }
            SetStatus("", suffix: path);
        }
        catch (Exception ex) { SetStatus(ex.Message); }
    }
}
