using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Manufacturing;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Services.Updates;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App;

public sealed partial class MainWindow
{
    private async Task OpenAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "打开光学系统",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                NativeOpticFileType,
                ArchiveFileType,
                OpticJsonFileType,
                CommercialOpticFileType,
                PlainSequentialFileType,
                new FilePickerFileType("所有文件") { Patterns = new[] { "*" } }
            }
        });
        if (files.Count > 0)
        {
            if (_application.Modes.CurrentMode == OpticalWorkbenchMode.NonSequential
                && files[0].Path.LocalPath.EndsWith(".zmx", StringComparison.OrdinalIgnoreCase))
            {
                await NonSequentialFileImport.ImportAsync(this, _application.NonSequential, files[0].Path.LocalPath);
                return;
            }
            if (files[0].Path.LocalPath.EndsWith(".starpack", StringComparison.OrdinalIgnoreCase))
            {
                await OpenProjectArchiveAsync(files[0].Path.LocalPath);
                return;
            }
            if (!await ConfirmUnsavedChangesAsync("打开另一个光学系统"))
            {
                return;
            }

            await _panels.SaveCurrentSessionAsync();
            await OpenWorkbenchFileAsync(files[0].Path.LocalPath);
        }
    }

    private Task OpenWorkbenchFileAsync(string path) =>
        OpenWorkbenchDocumentAsync("正在打开文件…", () => _application.Documents.OpenAsync(path));

    private Task OpenWorkbenchDocumentAsync(string message, Func<Task> open) =>
        WindowLoadingOperations.RunAsync(this, UiLocalization.Text(message),
            () => _panels.OpenDocumentAsync(open, SelectOpenedDocumentMode));

    private void SelectOpenedDocumentMode()
    {
        // Native projects carry an empty scene even for purely sequential lenses.
        // A populated scene does not require an import record or a particular extension.
        var mode = _application.Documents.GetSnapshot().NonSequential.HasScene
            ? OpticalWorkbenchMode.NonSequential
            : OpticalWorkbenchMode.Sequential;
        if (_application.Modes.CurrentMode == mode) return;
        _application.Modes.SwitchTo(mode);
        RefreshModeChrome();
    }

    internal async Task<bool> TrySaveProjectAsync(IStorageProvider storage, bool saveAs = false)
    {
        var currentPath = _application.Documents.CurrentPath;
        bool native = currentPath?.EndsWith(".staropt", StringComparison.OrdinalIgnoreCase) == true;
        if (!saveAs && native)
            return await TrySaveProjectToPathAsync(currentPath!);

        var name = Path.GetFileNameWithoutExtension(currentPath);
        if (string.IsNullOrWhiteSpace(name)) name = "optical-system";
        if (native) name += " - " + UiLocalization.Text("副本");
        var directory = Path.GetDirectoryName(currentPath);
        using var folder = Directory.Exists(directory) ? await storage.TryGetFolderFromPathAsync(directory) : null;
        using var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = saveAs ? UiLocalization.Text("另存为") : UiLocalization.Text("保存 STAROPT 项目"),
            SuggestedStartLocation = folder,
            SuggestedFileName = name + ".staropt",
            ShowOverwritePrompt = true,
            DefaultExtension = "staropt",
            FileTypeChoices = new[] { NativeOpticFileType }
        });
        if (file is null)
        {
            return false;
        }

        var path = file.Path.LocalPath;
        if (!path.EndsWith(".staropt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(UiLocalization.Text("工程文件名必须以 .staropt 结尾。"));
        return await TrySaveProjectToPathAsync(path);
    }

    internal async Task<bool> TrySaveProjectToPathAsync(string path)
    {
        var revision = _application.Documents.GetSnapshot().Revision;
        await WindowLoadingOperations.RunAsync(this, UiLocalization.Text("正在保存工程…"), () => _application.Documents.SaveAsync(path));
        var current = _application.Documents.GetSnapshot();
        return current.Revision == revision && !current.IsDirty;
    }

    private Task<bool> ConfirmUnsavedChangesAsync(string operationDescription, Window? owner = null)
    {
        return UnsavedChangesGuard.CanContinueAsync(
            _application.Documents.GetSnapshot().IsDirty || _panels.HasUnsavedToleranceChanges,
            () => new UnsavedChangesWindow(operationDescription)
                .ShowDialog<UnsavedChangesChoice>(owner ?? this),
            () => TrySaveAllChangesAsync(owner));
    }

    private async Task<bool> TrySaveAllChangesAsync(Window? owner = null)
    {
        if (_application.Documents.GetSnapshot().IsDirty && !await TrySaveProjectAsync((owner ?? this).StorageProvider))
        {
            return false;
        }

        if (_panels.HasUnsavedToleranceChanges && !await _panels.SaveUnsavedToleranceChangesAsync(owner ?? this))
            return false;
        return !_application.Documents.GetSnapshot().IsDirty && !_panels.HasUnsavedToleranceChanges;
    }

    private Task<bool> OpenLensLibraryProjectAsync(string path) =>
        OpenLibraryDocumentAsync(() => _application.Documents.OpenAsync(path));

    private Task<bool> OpenStockLensAsync(string lensId) =>
        OpenLibraryDocumentAsync(() => _application.Documents.OpenStockLensAsync(lensId));

    private async Task<bool> OpenLibraryDocumentAsync(Func<Task> open)
    {
        if (!await ConfirmUnsavedChangesAsync("打开镜头库中的光学系统"))
        {
            return false;
        }

        await _panels.SaveCurrentSessionAsync();
        await OpenWorkbenchDocumentAsync("正在载入镜头…", open);

        return true;
    }

    private async Task ExportCadAsync()
    {
        var documentName = _application.Documents.GetSnapshot().Name;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 CAD 模型",
            SuggestedFileName = CadSuggestedFileName(documentName),
            DefaultExtension = "step",
            FileTypeChoices = new[] { StepCadFileType }
        });
        if (file is null)
        {
            return;
        }

        _statusText.Text = "正在生成 STEP CAD 模型…";
        var result = await _application.CadExport.ExportAsync(
            file.Path.LocalPath,
            new CadExportOptionsDto(CadExportFormat.Step));
        var warning = result.Warnings is { Count: > 0 }
            ? $"；警告：{string.Join(" ", result.Warnings)}"
            : string.Empty;
        _statusText.Text =
            $"CAD 已导出：{Path.GetFileName(result.Path)}"
            + $"（{result.PartCount} 个零件，{result.TriangleCount:N0} 个三角形，"
            + $"{result.ByteCount / 1024.0:0.#} KB）"
            + warning;
    }

    private static string CadSuggestedFileName(string documentName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safeName = new string(documentName
            .Select(character => invalid.Contains(character) ? '-' : character)
            .ToArray())
            .Trim()
            .Trim('.');
        return $"{(string.IsNullOrWhiteSpace(safeName) ? "optical-system" : safeName)}.step";
    }

    private async Task ShowAboutAsync()
    {
        using var authorStream = Avalonia.Platform.AssetLoader.Open(
            new Uri("avares://OpticalSystemDesign.App/Assets/Author.jpg"));
        using var authorBitmap = new Bitmap(authorStream);
        Window? dialog = null;
        var recoveryStoppedForUpdate = false;
        dialog = CreateAboutDialog(authorBitmap, handoff: async prepared =>
        {
            if (_closed || _closeInProgress || _pendingOtaUpdate is not null) return false;
            // Updating and saving are separate choices. Keep About and its verified
            // download open when the user cancels this prompt or a chosen save.
            if (!await WindowsOtaHandoff.ConfirmShutdownAsync(
                () => ConfirmUnsavedChangesAsync("安装更新并重启程序", dialog))) return false;
            if (_closed || _closeInProgress || dialog?.IsVisible != true) return false;
            _pendingOtaUpdate = prepared;
            prepared.HandedOff = true; // Closing About must not delete the verified download.
            dialog!.Close();
            Close();
            return true;
        }, macPrepare: async () =>
        {
            if (_closed || _closeInProgress || _pendingOtaUpdate is not null) return false;
            _closeInProgress = true;
            try
            {
                var prepared = await Services.Updates.OtaShutdownGuard.PrepareAsync(
                    async () => await ConfirmUnsavedChangesAsync("安装更新并重启程序", dialog) && dialog?.IsVisible == true,
                    async () => { SaveLayout(); return _laboratories is null || await _laboratories.TryCloseAsync(); },
                    async () =>
                    {
                        await _panels.SaveCurrentSessionAsync();
                        await _autoSaveWrite;
                        _recoveryTimer?.Stop();
                        if (_recovery is not null)
                        {
                            recoveryStoppedForUpdate = true;
                            await _recovery.StopAsync(cleanExit: true);
                        }
                    });
                // Establish consent before entering the native install reply:
                // a synchronous/reentrant AppKit quit must not ask to save again.
                _macOtaPrepared = prepared;
                return prepared;
            }
            finally { _closeInProgress = false; }
        }, macClosePrepared: () =>
        {
            _closeAfterPersistence = true;
            dialog!.Close();
            Close();
        }, macPreparationCancelled: () =>
        {
            _macOtaPrepared = false;
            if (!recoveryStoppedForUpdate || _closed) return;
            recoveryStoppedForUpdate = false;
            // A denied native install (for example another running instance)
            // must leave the editor's periodic recovery protection working.
            try { _recovery = new(_application.Documents, DocumentRecoveryStore.DefaultDirectory); _recoveryTimer?.Start(); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            { _statusText.Text = $"工程恢复保护未启动：{exception.Message}"; }
        });
        await dialog.ShowDialog(this);
    }

    internal static Window CreateAboutDialog(Bitmap authorBitmap, IReleaseUpdateService? updateService = null,
        Func<Uri, Task<bool>>? openReleasePage = null, Func<PreparedOtaUpdate, Task<bool>>? handoff = null,
        IOtaDownloader? downloader = null, Func<string?>? unavailableReason = null,
        Func<Task<bool>>? macPrepare = null, Action? macClosePrepared = null, Action? macPreparationCancelled = null)
    {
        ArgumentNullException.ThrowIfNull(authorBitmap);
        var dialog = new Window
        {
            Title = "关于 Optical System Design",
            Width = 680,
            Height = 600,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var closeButton = new Button { Name = "CloseAboutWindow", Content = "关闭", MinWidth = 88, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        closeButton.Click += (_, _) => dialog.Close();
        var versionText = new TextBlock
        {
            Name = "AboutVersion",
            Text = $"版本 {ProductVersionInfo.Current}",
            FontSize = DisplayTypography.Body,
            TextWrapping = TextWrapping.Wrap
        };
        versionText.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.MutedText);
        var brandText = new TextBlock
        {
            Name = "AboutPublisher",
            Text = "S.T.A.R. Labs 出品",
            FontSize = DisplayTypography.EmptyStateTitle
        };
        brandText.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
        var runtimeText = new TextBlock
        {
            Name = "AboutRuntime",
            Text = ".NET 10  ·  Avalonia 12  ·  Managed CPU"
        };
        runtimeText.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.MutedText);
        var details = new StackPanel
        {
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Name = "AboutProductName",
                    Text = "Optical System Design",
                    FontSize = DisplayTypography.EmptyStateIcon,
                    FontWeight = FontWeight.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                },
                versionText,
                new TextBlock { Name = "AboutBuild", Text = $"构建编号 {ProductVersionInfo.OtaBuildSequence.ToString(System.Globalization.CultureInfo.InvariantCulture)}", TextWrapping = TextWrapping.Wrap },
                new CompanyLogoControl
                {
                    Name = "AboutCompanyLogo", Width = 220, Height = 28,
                    HorizontalAlignment = HorizontalAlignment.Left
                },
                brandText,
                new TextBlock
                {
                    Text = "面向光学系统设计、光线追迹与像质分析的桌面软件。",
                    TextWrapping = TextWrapping.Wrap
                },
                runtimeText
            }
        };
        var main = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("190,*"),
            ColumnSpacing = 24
        };
        var portrait = new Border
        {
            Width = 180,
            Height = 180,
            CornerRadius = new CornerRadius(18),
            ClipToBounds = true,
            Child = new Image
            {
                Source = authorBitmap,
                Stretch = Stretch.UniformToFill
            }
        };
        portrait.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.SubtleSurface);
        Grid.SetColumn(details, 1);
        main.Children.Add(portrait);
        main.Children.Add(details);

        var root = new Grid
        {
            Margin = new Thickness(26),
            RowDefinitions = new RowDefinitions("*,Auto"),
            RowSpacing = 18
        };
        Control updates = OperatingSystem.IsMacOS() && updateService is null && macPrepare is not null && macClosePrepared is not null
            ? new MacSoftwareUpdatePanel(Services.Updates.MacOtaUpdater.Current, macPrepare, macClosePrepared, macPreparationCancelled)
            : new SoftwareUpdatePanel(updateService, openReleasePage, handoff, downloader, unavailableReason);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
        footer.Children.Add(updates);
        Grid.SetColumn(closeButton, 1);
        footer.Children.Add(closeButton);
        Grid.SetRow(footer, 1);
        root.Children.Add(new ScrollViewer
        {
            Name = "AboutDetailsScroll",
            Content = main,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });
        root.Children.Add(footer);
        dialog.Content = root;
        dialog.Closed += (_, _) => ((IDisposable)updates).Dispose();
        DisplayTypography.Apply(dialog);
        UiLocalization.Attach(dialog);
        return dialog;
    }
}
