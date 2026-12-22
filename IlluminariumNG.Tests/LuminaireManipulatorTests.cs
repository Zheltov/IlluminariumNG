using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public sealed class HeadlessEditorApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false, ShouldRenderOnUIThread = true });
}

public class LuminaireManipulatorTests
{
    [Test]
    public async Task PointerGesturesPreviewCommitUndoAndCancelInTheEditor()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var window = new EditorWindow(new JsonProjectFile(), new LuminaireCatalogViewModel(new EmptyCatalog()));
            window.Show();
            try
            {
                while (!((Control)window.Content!).IsEnabled)
                    await Task.Delay(5, timeout.Token);

                var mode = window.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "WorkMode");
                mode.SelectedIndex = 1;
                window.UpdateLayout();
                var viewport = ((Grid)window.Content!).GetVisualDescendants().OfType<TabControl>().Single();
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                var orbit = viewport.GetVisualDescendants().OfType<SceneView>().Single();
                window.Select(0);
                window.UpdateLayout();
                var heightField = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireHeight");
                var rollField = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireRoll");
                var tiltField = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireTilt");
                var xField = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireX");
                var yField = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireY");
                var menu = ((Grid)window.Content!).Children.OfType<Menu>().Single();
                var undo = (MenuItem)((MenuItem)menu.Items[1]!).Items[0]!;
                var original = window.Lights[0];
                var other = window.Lights[1];
                var applyFields = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Применить"));
                xField.Text = "NaN";
                applyFields.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(undo.IsEnabled, Is.False);
                xField.Text = (original.Position.X + 0.123f).ToString(CultureInfo.CurrentCulture);
                yField.Text = original.Position.Y.ToString(CultureInfo.CurrentCulture);
                applyFields.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.Lights[0].Position.X, Is.EqualTo(original.Position.X + 0.123).Within(0.000001));
                Assert.That(window.Lights[1], Is.SameAs(other));
                var unsnapped = window.Lights[0];
                var unchangedHandle = orbit.TranslatePoint(SceneView.PositionHandleCenter(orbit.Marker(unsnapped)), window)!.Value;
                window.MouseDown(unchangedHandle, MouseButton.Left);
                window.MouseUp(unchangedHandle, MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(unsnapped));
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.Lights[0], Is.SameAs(original));
                window.Select(0);
                window.UpdateLayout();

                var calculate = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Рассчитать"));
                calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (window.Result is null)
                    await Task.Delay(5, timeout.Token);
                var calculated = window.Result;
                window.UpdateLayout();
                var showPhotometry = window.GetVisualDescendants().OfType<CheckBox>().Single(box => box.Name == "ShowPhotometry");
                Assert.That(showPhotometry.IsChecked, Is.False);
                showPhotometry.IsChecked = true;
                var wireframe = window.SelectedWireframe;
                Assert.That(wireframe, Is.Not.Null);
                Assert.That(window.Result, Is.SameAs(calculated));
                Assert.That(undo.IsEnabled, Is.False);
                using var saved = new MemoryStream();
                await JsonProjectFile.WriteAsync(saved, new LightingProject(window.Room, [.. window.Lights]));
                var json = System.Text.Encoding.UTF8.GetString(saved.ToArray());
                Assert.That(json, Does.Not.Contain("photometryOverlay").IgnoreCase);
                window.Select(1);
                Assert.That(window.SelectedWireframe, Is.Not.Null);
                window.Select(-1);
                Assert.That(window.SelectedWireframe, Is.Null);
                window.Select(0);
                Assert.That(window.SelectedWireframe, Is.SameAs(wireframe));
                viewport.SelectedIndex = 0;
                window.UpdateLayout();
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                Assert.That(window.SelectedWireframe, Is.SameAs(wireframe));
                xField.Text = (original.Position.X + 0.123f).ToString(CultureInfo.CurrentCulture);
                applyFields.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.Lights[0].Position.X, Is.EqualTo(original.Position.X + 0.123).Within(0.000001));
                Assert.That(window.Result, Is.Null);
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                window.Select(0);
                calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (window.Result is null)
                    await Task.Delay(5, timeout.Token);
                calculated = window.Result;
                window.UpdateLayout();
                var xy = orbit.TranslatePoint(SceneView.PositionHandleCenter(orbit.Marker(original)), window)!.Value;
                var xyEnd = xy + new Vector(60, 30);
                var originalWirePoints = orbit.PhotometryPoints(original, wireframe!);
                window.MouseDown(xy, MouseButton.Left);
                window.MouseMove(xyEnd, RawInputModifiers.LeftMouseButton);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(orbit.DisplayedLight(0).Position, Is.Not.EqualTo(original.Position));
                Assert.That(orbit.PhotometryPoints(orbit.DisplayedLight(0), wireframe!), Is.Not.EqualTo(originalWirePoints));
                Assert.That(float.Parse(xField.Text!, CultureInfo.CurrentCulture), Is.Not.EqualTo(original.Position.X));
                Assert.That(undo.IsEnabled, Is.False);
                Assert.That(window.Result, Is.SameAs(calculated));
                window.MouseUp(xyEnd, MouseButton.Left);
                Assert.That(window.Result, Is.Null);
                Assert.That(window.Lights[0].Position, Is.Not.EqualTo(original.Position));
                Assert.That(window.Lights[0].Placement, Is.EqualTo(original.Placement));
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.Lights[0], Is.SameAs(original));
                window.Select(0);
                window.UpdateLayout();

                xy = orbit.TranslatePoint(SceneView.PositionHandleCenter(orbit.Marker(original)), window)!.Value;
                xyEnd = xy + new Vector(60, 30);
                originalWirePoints = orbit.PhotometryPoints(original, wireframe!);
                window.MouseDown(xy, MouseButton.Left);
                window.MouseMove(xyEnd, RawInputModifiers.LeftMouseButton);
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                window.MouseUp(xyEnd, MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(orbit.DisplayedLight(0), Is.SameAs(original));
                Assert.That(orbit.PhotometryPoints(orbit.DisplayedLight(0), wireframe!), Is.EqualTo(originalWirePoints));
                Assert.That(undo.IsEnabled, Is.False);

                window.MouseDown(xy, MouseButton.Left);
                window.MouseMove(xyEnd, RawInputModifiers.LeftMouseButton);
                orbit.StopInteraction();
                window.MouseUp(xyEnd, MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(undo.IsEnabled, Is.False);

                var gridSnap = window.GetVisualDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Сетка 0,25 м"));
                var geometrySnap = window.GetVisualDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Точки геометрии"));
                geometrySnap.IsChecked = false;
                var target = original.Position + new System.Numerics.Vector2(0.37f, 0.38f);
                var height = original.Placement.HeightIn(window.Room);
                var projectedMove = orbit.Project(target.X, target.Y, height) - orbit.Project(original.Position.X, original.Position.Y, height);
                xyEnd = xy + (Vector)projectedMove;
                window.MouseDown(xy, MouseButton.Left);
                window.MouseMove(xyEnd, RawInputModifiers.LeftMouseButton);
                Assert.That(float.Parse(xField.Text!, CultureInfo.CurrentCulture), Is.EqualTo(2.25).Within(0.00001));
                Assert.That(float.Parse(yField.Text!, CultureInfo.CurrentCulture), Is.EqualTo(2.5).Within(0.00001));
                window.MouseUp(xyEnd, MouseButton.Left);
                Assert.That(window.Lights[0].Position.X, Is.EqualTo(2.25).Within(0.00001));
                Assert.That(window.Lights[0].Position.Y, Is.EqualTo(2.5).Within(0.00001));
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                window.Select(0);
                window.UpdateLayout();
                gridSnap.IsChecked = false;
                xy = orbit.TranslatePoint(SceneView.PositionHandleCenter(orbit.Marker(original)), window)!.Value;
                xyEnd = xy + (Vector)projectedMove;
                window.MouseDown(xy, MouseButton.Left);
                window.MouseMove(xyEnd, RawInputModifiers.LeftMouseButton);
                window.MouseUp(xyEnd, MouseButton.Left);
                Assert.That(window.Lights[0].Position.X, Is.EqualTo(target.X).Within(0.0001));
                Assert.That(window.Lights[0].Position.Y, Is.EqualTo(target.Y).Within(0.0001));
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                window.Select(0);
                window.UpdateLayout();
                gridSnap.IsChecked = true;
                xy = orbit.TranslatePoint(SceneView.PositionHandleCenter(orbit.Marker(original)), window)!.Value;
                var outside = orbit.Project(-0.4, original.Position.Y, height) - orbit.Project(original.Position.X, original.Position.Y, height);
                window.MouseDown(xy, MouseButton.Left);
                window.MouseMove(xy + (Vector)outside, RawInputModifiers.LeftMouseButton);
                window.MouseUp(xy + (Vector)outside, MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(undo.IsEnabled, Is.False);
                geometrySnap.IsChecked = true;

                var tilted = original with { Placement = new LuminairePlacement(null, 90, 90, 0) };
                var arcPoints = orbit.TiltArc(tilted);
                var origin = orbit.Marker(tilted);
                var downDirection = orbit.Project(tilted.Position.X, tilted.Position.Y, window.Room.Height - 1) - origin;
                var forwardDirection = orbit.Project(tilted.Position.X, tilted.Position.Y + 1, window.Room.Height) - origin;
                var firstOffset = arcPoints[0] - origin;
                var lastOffset = arcPoints[^1] - origin;
                Assert.That(firstOffset.X * downDirection.Y - firstOffset.Y * downDirection.X, Is.EqualTo(0).Within(0.001));
                Assert.That(lastOffset.X * forwardDirection.Y - lastOffset.Y * forwardDirection.X, Is.EqualTo(0).Within(0.001));
                Assert.That(((Vector)firstOffset).Length, Is.GreaterThan(0));
                Assert.That(((Vector)lastOffset).Length, Is.GreaterThan(0));
                window.ApplyLightPlacement(tilted.Placement);
                var arcStart = orbit.TranslatePoint(arcPoints[^1], window)!.Value;
                var arcEnd = arcStart + orbit.HandleMotion(tilted, LuminaireHandle.Tilt) * 20;
                window.MouseDown(arcStart, MouseButton.Left);
                window.MouseMove(arcEnd, RawInputModifiers.LeftMouseButton);
                Assert.That(window.Lights[0].Placement.Tilt, Is.EqualTo(90));
                Assert.That(orbit.DisplayedLight(0).Placement.Tilt, Is.EqualTo(110).Within(2));
                Assert.That(double.Parse(tiltField.Text!, CultureInfo.CurrentCulture), Is.EqualTo(110).Within(2));
                window.MouseUp(arcEnd, MouseButton.Left);
                Assert.That(window.Lights[0].Placement.Tilt, Is.EqualTo(110).Within(2));
                Assert.That(window.Lights[0].Placement.Azimuth, Is.EqualTo(90));
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.Lights[0].Placement, Is.EqualTo(tilted.Placement));
                window.MouseDown(arcStart, MouseButton.Left);
                window.MouseMove(arcEnd, RawInputModifiers.LeftMouseButton);
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                window.MouseUp(arcEnd, MouseButton.Left);
                Assert.That(window.Lights[0].Placement, Is.EqualTo(tilted.Placement));
                window.MouseDown(arcStart, MouseButton.Left);
                window.MouseMove(arcEnd, RawInputModifiers.LeftMouseButton);
                orbit.StopInteraction();
                window.MouseUp(arcEnd, MouseButton.Left);
                Assert.That(window.Lights[0].Placement, Is.EqualTo(tilted.Placement));
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                window.Select(0);
                window.UpdateLayout();
                Point Handle(LuminaireHandle handle)
                {
                    return orbit.TranslatePoint(orbit.HandleCenter(orbit.Marker(window.Lights[0]), handle), window)!.Value;
                }

                var start = Handle(LuminaireHandle.Height);
                var lower = start + orbit.HandleMotion(original, LuminaireHandle.Height) * -0.5;
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(lower, RawInputModifiers.LeftMouseButton);
                Assert.That(double.Parse(heightField.Text!, CultureInfo.CurrentCulture), Is.EqualTo(window.Room.Height - 0.5).Within(0.03));
                Assert.That(window.Lights[0], Is.SameAs(original), "Preview does not alter the scene");
                Assert.That(orbit.PhotometryPoints(orbit.DisplayedLight(0), wireframe!), Is.Not.EqualTo(originalWirePoints));
                window.MouseUp(lower, MouseButton.Left);
                Assert.That(window.Lights[0].Placement.Height, Is.EqualTo(window.Room.Height - 0.5).Within(0.03));
                Assert.That(window.Lights[1], Is.SameAs(other));
                Assert.That(undo.IsEnabled, Is.True);
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(double.Parse(heightField.Text!, CultureInfo.CurrentCulture), Is.EqualTo(window.Room.Height));
                Assert.That(undo.IsEnabled, Is.False);

                SceneViewportTests.ChooseCameraTool(window, "Орбита");
                var cameraStart = orbit.TranslatePoint(new Point(20, 35), window)!.Value;
                var horizon = cameraStart + new Vector(0, SceneViewportTests.HorizonDrag);
                window.MouseDown(cameraStart, MouseButton.Left);
                window.MouseMove(horizon, RawInputModifiers.LeftMouseButton);
                window.MouseUp(horizon, MouseButton.Left);

                SceneViewportTests.ChooseCameraTool(window, "Выбор");
                var atHorizon = orbit.Marker(original);
                var horizonHandle = orbit.TranslatePoint(SceneView.PositionHandleCenter(atHorizon), window)!.Value;
                window.MouseDown(horizonHandle, MouseButton.Left);
                window.MouseMove(horizonHandle + new Vector(40, 40), RawInputModifiers.LeftMouseButton);
                window.MouseUp(horizonHandle + new Vector(40, 40), MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(undo.IsEnabled, Is.False);
                var marker = orbit.TranslatePoint(atHorizon, window)!.Value;
                var destination = marker + new Vector(30, 90);
                window.MouseDown(marker, MouseButton.Left);
                window.MouseMove(destination, RawInputModifiers.LeftMouseButton);
                window.MouseUp(destination, MouseButton.Left);
                var displacement = window.Lights[0].Position - original.Position;
                Assert.That(displacement.X * Math.Sin(-0.63) + displacement.Y * Math.Cos(-0.63),
                    Is.EqualTo(0).Within(1e-5));
                Assert.That(orbit.Marker(window.Lights[0]).X, Is.EqualTo(atHorizon.X + 30).Within(1));
                Assert.That(orbit.Marker(window.Lights[0]).Y, Is.EqualTo(atHorizon.Y).Within(1));
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.Lights[0], Is.SameAs(original));
                window.Select(0);
                window.UpdateLayout();

                SceneViewportTests.ChooseCameraTool(window, "Орбита");
                var cameraEnd = cameraStart + new Vector(130, 50);
                var positionBeforeOrbit = orbit.Marker(original);
                window.MouseDown(cameraStart, MouseButton.Left);
                window.MouseMove(cameraEnd, RawInputModifiers.LeftMouseButton);
                window.MouseUp(cameraEnd, MouseButton.Left);
                Assert.That(orbit.Marker(original), Is.Not.EqualTo(positionBeforeOrbit));
                Assert.That(window.Lights[0], Is.SameAs(original));

                SceneViewportTests.ChooseCameraTool(window, "Панорама");
                window.MouseDown(cameraStart, MouseButton.Left);
                window.MouseMove(cameraStart + new Vector(18, 22), RawInputModifiers.LeftMouseButton);
                window.MouseUp(cameraStart + new Vector(18, 22), MouseButton.Left);
                window.MouseWheel(cameraStart, new Vector(0, 1), RawInputModifiers.None);
                SceneViewportTests.ChooseCameraTool(window, "Выбор");
                foreach (var handle in new[] { LuminaireHandle.Azimuth, LuminaireHandle.Tilt, LuminaireHandle.Roll })
                {
                    start = Handle(handle);
                    var end = start + orbit.HandleMotion(original, handle) * 30;
                    var beforeWire = orbit.PhotometryPoints(original, wireframe!);
                    window.MouseDown(start, MouseButton.Left);
                    window.MouseMove(end, RawInputModifiers.LeftMouseButton);
                    Assert.That(orbit.PhotometryPoints(orbit.DisplayedLight(0), wireframe!), Is.Not.EqualTo(beforeWire));
                    Assert.That(window.Lights[1], Is.SameAs(other));
                    window.MouseUp(end, MouseButton.Left);
                    var expected = SceneView.DragPlacement(original.Placement, handle, 30, window.Room.Height);
                    var actual = window.Lights[0].Placement;
                    Assert.That(actual.Azimuth, Is.EqualTo(expected.Azimuth).Within(2));
                    Assert.That(actual.Tilt, Is.EqualTo(expected.Tilt).Within(2));
                    Assert.That(actual.Roll, Is.EqualTo(expected.Roll).Within(2));
                    undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.That(window.Lights[0], Is.SameAs(original));
                }

                start = Handle(LuminaireHandle.Roll);
                var rolled = start + orbit.HandleMotion(original, LuminaireHandle.Roll) * 30;
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(rolled, RawInputModifiers.LeftMouseButton);
                Assert.That(double.Parse(rollField.Text!, CultureInfo.CurrentCulture), Is.EqualTo(30).Within(2));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                window.MouseUp(rolled, MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(double.Parse(rollField.Text!, CultureInfo.CurrentCulture), Is.Zero);

                start = Handle(LuminaireHandle.Roll);
                rolled = start + orbit.HandleMotion(original, LuminaireHandle.Roll) * 30;
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(rolled, RawInputModifiers.LeftMouseButton);
                Assert.That(double.Parse(rollField.Text!, CultureInfo.CurrentCulture), Is.EqualTo(30).Within(2));
                viewport.SelectedIndex = 0;
                window.UpdateLayout();
                window.MouseUp(rolled, MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(double.Parse(rollField.Text!, CultureInfo.CurrentCulture), Is.Zero);
                viewport.SelectedIndex = 1;
                window.UpdateLayout();

                start = Handle(LuminaireHandle.Roll);
                rolled = start + orbit.HandleMotion(original, LuminaireHandle.Roll) * 30;
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(rolled, RawInputModifiers.LeftMouseButton);
                Assert.That(double.Parse(rollField.Text!, CultureInfo.CurrentCulture), Is.EqualTo(30).Within(2));
                mode.SelectedIndex = 0;
                window.UpdateLayout();
                window.MouseUp(rolled, MouseButton.Left);
                Assert.That(viewport.SelectedIndex, Is.EqualTo(1));
                Assert.That(window.Selected, Is.EqualTo(-1));
                Assert.That(window.SelectedWireframe, Is.Null);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(undo.IsEnabled, Is.False);
                mode.SelectedIndex = 1;
                window.UpdateLayout();
                window.Select(0);
                Assert.That(window.SelectedWireframe, Is.SameAs(wireframe));

                start = Handle(LuminaireHandle.Roll);
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(rolled, RawInputModifiers.LeftMouseButton);
                orbit.StopInteraction();
                window.MouseUp(rolled, MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(double.Parse(rollField.Text!, CultureInfo.CurrentCulture), Is.Zero);

                start = Handle(LuminaireHandle.Roll);
                window.MouseDown(start, MouseButton.Left);
                window.MouseUp(start, MouseButton.Left);
                Assert.That(undo.IsEnabled, Is.False);

                var apply = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Применить"));
                rollField.Text = "не число";
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(undo.IsEnabled, Is.False);
                rollField.Text = "45";
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.Lights[0].Placement.Roll, Is.EqualTo(45));
                window.Select(1);
                Assert.That(double.Parse(rollField.Text!, CultureInfo.CurrentCulture), Is.Zero);
                window.Select(0);
                Assert.That(double.Parse(rollField.Text!, CultureInfo.CurrentCulture), Is.EqualTo(45));
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(double.Parse(rollField.Text!, CultureInfo.CurrentCulture), Is.Zero);
                showPhotometry.IsChecked = false;
                Assert.That(window.SelectedWireframe, Is.Null);
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }

    [Test]
    public async Task TwoCatalogInstancesKeepIndependentSettingsWithoutTheirSourceFiles()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var iesPath = Path.Combine(directory.FullName, "model.ies");
            var catalogPath = Path.Combine(directory.FullName, "catalog.db");
            await File.WriteAllTextAsync(iesPath, IesPhotometryReaderTests.PhotometricData, timeout.Token);
            var catalog = new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(catalogPath));
            var adapter = new JsonProjectFile();
            var window = new EditorWindow(adapter, catalog);
            window.Show();
            try
            {
                var layout = (Grid)window.Content!;
                var mode = window.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "WorkMode");
                var viewport = layout.GetVisualDescendants().OfType<TabControl>().Single();
                var menu = layout.Children.OfType<Menu>().Single();
                var catalogItem = menu.Items.Cast<MenuItem>().Single(item => Equals(item.Header, "Каталог…"));
                var calculate = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Рассчитать"));

                async Task<LuminaireCatalogWindow> OpenCatalog(Control trigger)
                {
                    var point = trigger.TranslatePoint(
                        new Point(trigger.Bounds.Width / 2, trigger.Bounds.Height / 2), window)!.Value;
                    window.MouseDown(point, MouseButton.Left);
                    window.MouseUp(point, MouseButton.Left);
                    while (!window.OwnedWindows.OfType<LuminaireCatalogWindow>().Any())
                        await Task.Delay(5, timeout.Token);

                    return window.OwnedWindows.OfType<LuminaireCatalogWindow>().Single();
                }

                async Task InvokeCatalogCommand(LuminaireCatalogWindow dialog, string label)
                {
                    dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    while (!layout.IsEnabled)
                        await Task.Delay(5, timeout.Token);
                }

                viewport.SelectedIndex = 1;
                var originalLights = window.Lights.ToArray();
                var dialog = await OpenCatalog(catalogItem);
                var search = dialog.GetVisualDescendants().OfType<TextBox>().Single();
                var models = dialog.GetVisualDescendants().OfType<ListBox>().Single();
                Assert.That(models.Items, Is.Empty);
                await using (var ies = File.OpenRead(iesPath))
                    await dialog.ImportPhotometry(ies, Path.GetFileName(iesPath));
                var imported = (CatalogModel)models.Items.Cast<object>().Single();
                Assert.That(models.SelectedItem, Is.SameAs(imported));
                search.Text = "несуществующая модель";
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Assert.That(models.Items, Is.Empty);
                Assert.That(dialog.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Разместить на плане")).IsEnabled, Is.False);
                search.Text = (string.IsNullOrEmpty(imported.Manufacturer) ? imported.Name : imported.Manufacturer).ToUpperInvariant();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Assert.That(models.Items.Cast<CatalogModel>().Single(), Is.SameAs(imported));
                models.SelectedItem = imported;
                await InvokeCatalogCommand(dialog, "Закрыть");
                Assert.That(window.OwnedWindows, Is.Empty);
                Assert.That(mode.SelectedIndex, Is.Zero);
                Assert.That(viewport.SelectedIndex, Is.EqualTo(1));
                Assert.That(window.Lights, Is.EqualTo(originalLights));

                dialog = await OpenCatalog(catalogItem);
                await InvokeCatalogCommand(dialog, "Разместить на плане");
                Assert.That(mode.SelectedIndex, Is.EqualTo(1));
                Assert.That(viewport.SelectedIndex, Is.Zero);
                window.UpdateLayout();
                var placementPlan = viewport.GetVisualDescendants().OfType<SceneView>().Single();
                Assert.That(placementPlan.HasDraft, Is.True);
                Assert.That(window.Lights, Is.EqualTo(originalLights));
                mode.SelectedIndex = 0;
                mode.SelectedIndex = 1;
                Assert.That(placementPlan.HasDraft, Is.False);

                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                var add = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Добавить…"));
                dialog = await OpenCatalog(add);
                Assert.That(window.Lights, Is.EqualTo(originalLights));
                await InvokeCatalogCommand(dialog, "Закрыть");
                Assert.That(viewport.SelectedIndex, Is.EqualTo(1));
                Assert.That(window.Lights, Is.EqualTo(originalLights));

                var initialCount = window.Lights.Count;
                for (var index = 0; index < 2; index++)
                {
                    if (index == 1)
                    {
                        SceneViewportTests.ClickMode(window, mode, 0);
                        Assert.That(window.Selected, Is.EqualTo(-1));
                        Assert.That(window.Lights, Has.Count.EqualTo(initialCount + 1));
                        Assert.That(window.GetVisualDescendants().Contains(add), Is.False);
                        Assert.That(window.GetVisualDescendants().OfType<Button>()
                            .Single(button => Equals(button.Content, "Новый контур")).IsEffectivelyVisible, Is.True);
                        Assert.That(window.GetVisualDescendants().OfType<TextBox>()
                            .Any(box => box.Name == "LuminaireRoll" && box.IsEffectivelyVisible), Is.False);
                    }

                    viewport.SelectedIndex = index;
                    window.UpdateLayout();
                    SceneViewportTests.ChooseCameraTool(window, "Панорама");
                    dialog = await OpenCatalog(index == 0 ? add : catalogItem);
                    await InvokeCatalogCommand(dialog, "Разместить на плане");
                    Assert.That(viewport.SelectedIndex, Is.Zero);
                    Assert.That(SceneViewportTests.CameraButton(window, "Выбор").IsChecked, Is.True);
                    Assert.That(mode.SelectedIndex, Is.EqualTo(1));
                    Assert.That(window.Lights, Has.Count.EqualTo(initialCount + index));
                    window.UpdateLayout();
                    Assert.That(add.IsEffectivelyVisible, Is.True);
                    var plan = viewport.GetVisualDescendants().OfType<SceneView>().Single();
                    var point = plan.TranslatePoint(plan.Marker(window.Lights[index]), window)!.Value;
                    window.MouseDown(point, MouseButton.Left);
                    window.MouseUp(point, MouseButton.Left);
                    Assert.That(window.Selected, Is.EqualTo(initialCount + index));
                    window.UpdateLayout();

                    var apply = window.GetVisualDescendants().OfType<Button>()
                        .Single(button => Equals(button.Content, "Применить"));
                    var roll = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireRoll");
                    var height = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireHeight");
                    var ceiling = window.GetVisualDescendants().OfType<CheckBox>()
                        .Single(box => Equals(box.Content, "У потолка"));
                    ceiling.IsChecked = false;
                    height.Text = (index + 1).ToString(CultureInfo.CurrentCulture);
                    roll.Text = (30 + index * 45).ToString(CultureInfo.CurrentCulture);
                    apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                var first = window.Lights[initialCount];
                var second = window.Lights[initialCount + 1];
                Assert.That(first.Distribution, Is.SameAs(second.Distribution));
                Assert.That(first.Placement, Is.EqualTo(new LuminairePlacement(1, 0, 0, 30)));
                Assert.That(second.Placement, Is.EqualTo(new LuminairePlacement(2, 0, 0, 75)));
                Assert.That(first.Position, Is.Not.EqualTo(second.Position));

                calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (window.Result is null)
                    await Task.Delay(5, timeout.Token);
                var originalMap = window.Result;
                var project = new LightingProject(window.Room, [.. window.Lights]);
                var projectPath = Path.Combine(directory.FullName, "portable.json");
                await adapter.SaveAsync(projectPath, project);
                File.Delete(iesPath);
                File.Delete(catalogPath);
                await using var stream = File.OpenRead(projectPath);
                var reopened = await adapter.ReadAsync(stream);
                Assert.That(reopened.Lights.Select(light => light.Placement),
                    Is.EqualTo(project.Lights.Select(light => light.Placement)));
                var reopenedMap = Illuminance.Calculate(reopened.Room!, reopened.Lights, timeout.Token);
                for (var x = 0; x < Illuminance.Columns; x++)
                {
                    for (var y = 0; y < Illuminance.Rows; y++)
                        Assert.That(reopenedMap[x, y], Is.EqualTo(originalMap[x, y]).Within(1e-6));
                }

                return true;
            }
            finally
            {
                // The editor is intentionally dirty. Hide it without triggering the save confirmation.
                window.Hide();
                directory.Delete(true);
            }
        }, timeout.Token);
    }

    internal sealed class EmptyCatalog : ILuminaireCatalogStore
    {
        public IReadOnlyList<CatalogModel> Load() => [];
        public void Add(CatalogModel model) => throw new NotSupportedException();
    }
}
