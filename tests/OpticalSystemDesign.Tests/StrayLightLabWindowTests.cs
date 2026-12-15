using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Laboratories;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.StrayLight;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class StrayLightLabWindowTests
{
    [Fact]
    public async Task OwnedLaboratoryRunsAndInvalidatesWithoutChangingScene()
    {
        using var session=SafeHeadlessUnitTestSession.StartNew(typeof(NonSequentialSceneWorkspaceTests));
        await session.Dispatch(async ()=>
        {
            var language=UiLocalization.CurrentLanguage;
            using var app=WorkbenchApplication.Create("cooke");
            var revision=app.Events.Revision;
            var identity=app.NonSequential.GetDesignSceneIdentity();
            var w=new StrayLightWindow(app);
            try
            {
                T Find<T>(string name) where T:Control=>w.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
                void Tick() {Dispatcher.UIThread.RunJobs();w.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();}
                void Capture(string name)
                {
                    Tick();
                    using var frame=w.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    var folder=Environment.GetEnvironmentVariable("STRAY_LIGHT_CAPTURE");
                    if(!string.IsNullOrWhiteSpace(folder))
                    {
                        Directory.CreateDirectory(folder);
                        frame.Save(Path.Combine(folder,name+".png"),PngBitmapEncoderOptions.Default);
                    }
                }
                ThemeApplicationService.Apply(Avalonia.Application.Current!,"Light");
                UiLocalization.Apply("zh-CN");
                w.Show();Tick();
                for(int i=0;i<300&&!Find<Button>("stray-run").IsEnabled;i++) {await Task.Delay(10);Tick();}
                Assert.True(w.Model!=null,Find<TextBlock>("stray-status").Text);
                Capture("housing");
                var tables=Find<TabControl>("stray-tables");
                tables.SelectedIndex=1;Tick();
                Assert.Equal(w.Model.Section.Interfaces.Count,Find<DataGrid>("stray-stations").ItemsSource.Cast<object>().Count());
                Capture("stations");
                tables.SelectedIndex=2;Tick();
                Assert.Equal(2,Find<DataGrid>("stray-gaps").ItemsSource.Cast<object>().Count());
                Capture("gaps");
                tables.SelectedIndex=3;Tick();
                Assert.Single(Find<DataGrid>("stray-apertures").ItemsSource.Cast<object>());
                Capture("surface-stop");
                tables.SelectedIndex=0;Tick();
                var section=Find<StrayLightPlot>("stray-section");
                var center=w.Model.Mounts[1];
                Find<DataGrid>("stray-mounts").SelectedIndex=1;
                section.Inspect(center.Front,center.Back);
                Capture("seat");
                section.Fit();
                Find<TextBox>("stray-rays").Text="128";
                Find<TextBox>("stray-cut").Text="0.0001";
                Tick();
                Assert.Null(w.Model);
                await w.Compute(true);Tick();
                Assert.True(w.Results.Count==7,Find<TextBlock>("stray-status").Text);
                var grid=Find<DataGrid>("stray-results");
                Assert.Equal(w.Results.MaxBy(x=>x.Pst),grid.SelectedItem);
                Capture("scan");
                grid.SelectedIndex=0;
                var tabs=Find<TabControl>("stray-tabs");
                tabs.SelectedIndex=2;Tick();
                Assert.Equal(3,w.GetVisualDescendants().OfType<Image>().Count(i=>i.Source is WriteableBitmap));
                Capture("image");
                tabs.SelectedIndex=0;
                var full=Find<CheckBox>("stray-full");
                full.IsChecked=true;
                Capture("paths");
                Assert.True(section.Full);
                full.IsChecked=false;
                w.Width=850;w.Height=620;
                ThemeApplicationService.Apply(Avalonia.Application.Current!,"Dark");
                UiLocalization.Apply("en-US"); Tick();
                Capture("english");
                Assert.Equal(7,w.Results.Count);Assert.Equal(revision,app.Events.Revision);
                Assert.Equal(identity,app.NonSequential.GetDesignSceneIdentity());
                app.NonSequential.AddObject(Application.Contracts.NonSequentialObjectKind.Sphere);
                Tick();Assert.Empty(w.Results);Assert.Null(w.Model);
                Assert.False(Find<Button>("stray-save").IsEnabled);
                UiLocalization.Apply("zh-CN");ThemeApplicationService.Apply(Avalonia.Application.Current!,"Light");
                w.Width=1190;w.Height=810;Tick();
                Find<CheckBox>("stray-gap-baffles").IsChecked=true;Tick();
                Assert.Null(w.Model);
                await w.Compute(false);Tick();
                tables.SelectedIndex=3;Tick();
                Assert.True(w.Model?.Diaphragms.Count==3,Find<TextBlock>("stray-status").Text);
                Capture("gap-baffles");
                Find<CheckBox>("stray-gap-baffles").IsChecked=false;Tick();
                Tick();Assert.Empty(w.Results);Assert.Null(w.Model);
                Assert.False(Find<Button>("stray-save").IsEnabled);
                await app.Documents.OpenAsync(SequentialExampleCatalog.Examples.Single(example =>
                    example.RelativePath=="Objectives/Double Gauss 28 degree field.zmx").FilePath);
                Tick();
                Find<ComboBox>("stray-loading").SelectedIndex=(int)Loading.Both;
                await w.Compute(false);Tick();
                Assert.True(w.Model?.Section.HasLands,Find<TextBlock>("stray-status").Text);
                Assert.False(Find<Button>("stray-run").IsEnabled);
                Assert.True(Find<Button>("stray-save").IsEnabled);
                Assert.Equal(2,Find<ComboBox>("stray-format").SelectedIndex);
                Capture("double-gauss");
                tables.SelectedIndex=0;Tick();
                var shoulder=w.Model!.Mounts[w.Model.FrontCount-1];
                section.Inspect(shoulder.Front,shoulder.Back);
                Capture("front-shoulder");
                shoulder=w.Model.Mounts[w.Model.FrontCount];
                section.Inspect(shoulder.Front,shoulder.Back);
                Capture("rear-shoulder");
                section.Fit();tables.SelectedIndex=3;Tick();
                var stop=Assert.Single(w.Model!.Diaphragms);
                Assert.Equal(ApertureMount.Plate,stop.Mount);
                section.Inspect(stop);
                Capture("stop-seats");
                section.Inspect(stop);
                Capture("stop-edge");
                section.Fit();tables.SelectedIndex=4;Tick();
                Capture("stop-parts");
                Find<CheckBox>("stray-refit").IsChecked=true;Tick();
                Assert.Null(w.Model);
                Assert.True(Find<Button>("stray-run").IsEnabled);
            }
            finally
            {
                w.Close();UiLocalization.Apply(language);ThemeApplicationService.Apply(Avalonia.Application.Current!,"Light");
            }
        },CancellationToken.None);
    }

    [Fact]
    public async Task ExportedSceneReopensWithMechanicalFacesAndReplayableLight()
    {
        using var files=new CameraSensorFileTests.TemporaryFiles();
        var lens=Optic.CreateCookeTriplet();
        var model=new Housing(lens,new());
        var doc=model.Illuminate(new(8,90),1,32);
        var path=files.Path("model.staropt");
        await StarOptProjectStore.SaveAsync(new([lens],0,NonSequentialDocument:doc),path);
        var loaded=await StarOptProjectStore.LoadAsync(path);
        Assert.Equal(doc.Objects.Count,loaded.NonSequentialDocument!.Objects.Count);
        var t=new NonSequentialDocumentTracer();
        var request=new NonSequentialDocumentTraceRequest(MinimumRelativeIntensity:.0001);
        Assert.Equal(t.Trace(doc,lens.Materials,request).EnergyBalance,
            t.Trace(loaded.NonSequentialDocument,loaded.Configurations[0].Materials,request).EnergyBalance);
        var stl=LabOutput.Stl(model.Parts);
        Assert.Equal(84+50*2*128*model.Surfaces.Count,stl.Length);
        Assert.Equal((byte)183,LabOutput.Composite(183,0,1));
        Assert.Equal((byte)188,LabOutput.Composite(0,.5,1));
        Assert.Equal((byte)255,LabOutput.Composite(0,1,1));
    }
}
