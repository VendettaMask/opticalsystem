using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.NonSequential;
using Dto = OpticalSystemDesign.Application.Contracts;
using Transform = OpticalSystemDesign.Core.NonSequential.NonSequentialTransform;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialTransformTests
{
    private static NonSequentialObjectDefinition Part(CoordinateSystem pose, Guid? parent = null) =>
        NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Null) with { LocalCoordinateSystem = pose, ReferenceObjectId = parent };

    private static NonSequentialDocument Scene(params NonSequentialObjectDefinition[] items) =>
        new("Bench", [new("Reference", 550, 1, true)], items);

    private static void Near(Vector3D expected, Vector3D actual) => Assert.InRange((expected - actual).Length, 0, 1e-10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HierarchyMovesOnceAndRotationPreservesConvention(bool intrinsic)
    {
        var basePart = Part(new(new(12, 1, 0), 0, 0, 90));
        var parent = Part(new CoordinateSystem(new(1, 2, 3), 15, -90, 12) { IntrinsicXyz = intrinsic }, basePart.Id);
        var middle = Part(new(new(0, 0, 4), 3, 6, 9), parent.Id);
        var child = Part(new(new(0, -3, 1)), middle.Id);
        var peer = Part(new(new(-2, 5, 7)));
        var scene = Scene(basePart, parent, middle, child, peer);
        Guid[] selection = [parent.Id, child.Id, peer.Id];
        var testPoint = new Vector3D(0.4, 1, -2);
        var original = selection.Select(id => scene.ToWorldPoint(id, testPoint)).ToArray();
        var shift = scene.ToWorldDirection(parent.Id, new(2, 1, 0));
        new Transform.Move(new(2, 1, 0), Local: true).Apply(scene, selection);
        for (var i = 0; i < selection.Length; i++) Near(original[i] + shift, scene.ToWorldPoint(selection[i], testPoint));
        var pivot = new Vector3D(-3, 1, 4);
        new Transform.Rotate(new(0, 0, 4), 90, pivot).Apply(scene, selection);
        for (var i = 0; i < selection.Length; i++)
        {
            var arm = original[i] + shift - pivot;
            Near(pivot + new Vector3D(-arm.Y, arm.X, arm.Z), scene.ToWorldPoint(selection[i], testPoint));
        }
        Assert.Equal(child.LocalCoordinateSystem, scene.FindObject(child.Id).LocalCoordinateSystem);
        Assert.Equal(intrinsic, scene.FindObject(parent.Id).LocalCoordinateSystem.IntrinsicXyz);
        Assert.Equal(basePart, scene.FindObject(basePart.Id));
        new Transform.Move(new(22, 4, 5), Absolute: true).Apply(scene, selection);
        Near(new(22, 4, 5), scene.ToWorldPoint(parent.Id, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SmallRotationsDoNotFlipTheOtherTiltColumns(bool intrinsic)
    {
        var item = Part(new CoordinateSystem(default, 0, 180) { IntrinsicXyz = intrinsic });
        var scene = Scene(item);
        new Transform.Rotate(new(0, 1, 0), 0.5).Apply(scene, [item.Id]);
        var pose = scene.FindObject(item.Id).LocalCoordinateSystem;
        Assert.Equal(180.5, pose.RotationYDegrees, 10);
        Assert.Equal(0, pose.RotationXDegrees, 10);
        Assert.Equal(0, pose.RotationZDegrees, 10);
    }

    [Fact]
    public void AlignmentUsesTargetFrameAndNeverMovesTarget()
    {
        var item = Part(new CoordinateSystem(new(3, 7, 1), 31, 19, 0) { IntrinsicXyz = true });
        var target = Part(new(new(12, 10, 6), 0, 0, 90));
        var child = Part(new(new(1, 2, 3)), item.Id);
        var scene = Scene(item, target, child);
        new Transform.Align(target.Id, true, false, false, true, TargetAxes: true).Apply(scene, [item.Id]);
        Near(new(3, 10, 1), scene.ToWorldPoint(item.Id, default));
        Near(new(0, 1, 0), scene.ToWorldDirection(item.Id, new(1, 0, 0)));
        Near(new(1, 11, 4), scene.ToWorldPoint(child.Id, default));
        new Transform.Rotate(new(1, 0, 0), 90, Local: true).Apply(scene, [item.Id]);
        Near(new(0, 0, 1), scene.ToWorldDirection(item.Id, new(0, 1, 0)));
        var before = scene.Objects.ToArray();
        Assert.Throws<ArgumentException>(() => new Transform.Align(child.Id, true, true, true, false).Apply(scene, [item.Id]));
        Assert.Throws<ArgumentException>(() => new Transform.Rotate(default, 90).Apply(scene, [item.Id]));
        Assert.Throws<ArgumentException>(() => new Transform.Move(new(double.NaN, 0, 0)).Apply(scene, [item.Id]));
        Assert.Equal(before, scene.Objects);
        Assert.Equal(target, scene.FindObject(target.Id));
    }

    [Fact]
    public async Task AssemblyDialogsApplyToRealSelectionAndUndoAsOneChange()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var service = app.NonSequential;
            var a = service.AddObject(Dto.NonSequentialObjectKind.StandardLens);
            var b = service.AddObject(Dto.NonSequentialObjectKind.Box);
            var target = service.AddObject(Dto.NonSequentialObjectKind.DetectorRectangle);
            service.TransformObjects([a], new Transform.Move(new(0, 0, 0), Absolute: true));
            service.TransformObjects([b], new Transform.Move(new(1, 0, 0), Absolute: true));
            service.TransformObjects([target], new Transform.Move(new(12, 2, 4), Absolute: true));
            using var panel = new NonSequentialObjectEditorPanel(service, app.Events);
            var owner = new Window { Content = panel, Width = 1300, Height = 850 };
            void Tick() { Dispatcher.UIThread.RunJobs(); owner.UpdateLayout(); foreach (var window in owner.OwnedWindows) window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            T Field<T>(string key) where T : Control => owner.OwnedWindows.Single().GetVisualDescendants().OfType<T>().Single(c => c.Name == "nsc-" + key);
            void Open(string mode)
            {
                panel.SelectObjects([a, b]); Tick();
                panel.OpenTransform(mode, [a, b]); Tick();
            }
            void Apply()
            {
                Field<Button>("transform-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
            }
            try
            {
                owner.Show(); Tick();
                Open("move");
                Field<TextBox>("transform-delta-x").Text = "NaN";
                Apply();
                Assert.True(Field<TextBlock>("transform-error").IsVisible);
                Near(default, service.GetWorldOrigin(a));
                Field<ComboBox>("transform-method").SelectedIndex = 2;
                Field<TextBox>("transform-distance").Text = "5";
                Apply();
                Assert.Empty(owner.OwnedWindows);
                Near(new(0, 0, 5), service.GetWorldOrigin(a));
                Near(new(1, 0, 5), service.GetWorldOrigin(b));
                Assert.True(app.Documents.Undo()); Tick();
                Near(default, service.GetWorldOrigin(a));
                Near(new(1, 0, 0), service.GetWorldOrigin(b));
                Open("rotate");
                Field<RadioButton>("axis-2").IsChecked = true;
                Field<TextBox>("transform-angle").Text = "90";
                Tick(); NonSequentialWorkspacePresentationTests.Capture(owner.OwnedWindows.Single(), "rotate");
                Apply();
                Near(new(0, 1, 0), service.GetWorldOrigin(b));
                Open("align");
                Tick(); NonSequentialWorkspacePresentationTests.Capture(owner.OwnedWindows.Single(), "align");
                Apply();
                Near(new(12, 2, 4), service.GetWorldOrigin(a));
                Near(new(12, 3, 4), service.GetWorldOrigin(b));
                Near(new(12, 2, 4), service.GetWorldOrigin(target));
                Assert.True(app.Documents.Undo()); Tick();
                Near(new(0, 1, 0), service.GetWorldOrigin(b));
                Open("move");
                NonSequentialWorkspacePresentationTests.Capture(owner.OwnedWindows.Single(), "move");
                owner.OwnedWindows.Single().Close(); Tick();
                Near(default, service.GetWorldOrigin(a));
            }
            finally { owner.Close(); }
        }, CancellationToken.None);
    }
}
