using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public sealed class HeadlessEditorApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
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

                window.Select(0);
                var viewport = ((Grid)window.Content!).Children.OfType<TabControl>().Single();
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                var orbit = viewport.GetVisualDescendants().OfType<SceneView>().Single();
                var heightField = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireHeight");
                var rollField = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireRoll");
                var menu = ((Grid)window.Content!).Children.OfType<Menu>().Single();
                var undo = (MenuItem)((MenuItem)menu.Items[1]!).Items[0]!;
                var original = window.Lights[0];
                var other = window.Lights[1];
                Point Handle(LuminaireHandle handle) =>
                    orbit.TranslatePoint(orbit.HandleCenter(orbit.Marker(window.Lights[0]), handle), window)!.Value;

                var start = Handle(LuminaireHandle.Height);
                var lower = start + orbit.HandleMotion(original, LuminaireHandle.Height) * -0.5;
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(lower, RawInputModifiers.LeftMouseButton);
                Assert.That(double.Parse(heightField.Text!), Is.EqualTo(window.Room.Height - 0.5).Within(0.03));
                Assert.That(window.Lights[0], Is.SameAs(original), "Preview does not alter the scene");
                window.MouseUp(lower, MouseButton.Left);
                Assert.That(window.Lights[0].Placement.Height, Is.EqualTo(window.Room.Height - 0.5).Within(0.03));
                Assert.That(window.Lights[1], Is.SameAs(other));
                Assert.That(undo.IsEnabled, Is.True);
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(double.Parse(heightField.Text!), Is.EqualTo(window.Room.Height));
                Assert.That(undo.IsEnabled, Is.False);

                var cameraStart = orbit.TranslatePoint(new Point(20, 35), window)!.Value;
                var cameraEnd = cameraStart + new Vector(130, 0);
                var positionBeforeOrbit = orbit.Marker(original);
                window.MouseDown(cameraStart, MouseButton.Left);
                window.MouseMove(cameraEnd, RawInputModifiers.LeftMouseButton);
                window.MouseUp(cameraEnd, MouseButton.Left);
                Assert.That(orbit.Marker(original), Is.Not.EqualTo(positionBeforeOrbit));
                Assert.That(window.Lights[0], Is.SameAs(original));

                foreach (var handle in new[] { LuminaireHandle.Azimuth, LuminaireHandle.Tilt, LuminaireHandle.Roll })
                {
                    start = Handle(handle);
                    var end = start + orbit.HandleMotion(original, handle) * 30;
                    window.MouseDown(start, MouseButton.Left);
                    window.MouseMove(end, RawInputModifiers.LeftMouseButton);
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
                Assert.That(double.Parse(rollField.Text!), Is.EqualTo(30).Within(2));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                window.MouseUp(rolled, MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(double.Parse(rollField.Text!), Is.Zero);

                start = Handle(LuminaireHandle.Roll);
                rolled = start + orbit.HandleMotion(original, LuminaireHandle.Roll) * 30;
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(rolled, RawInputModifiers.LeftMouseButton);
                Assert.That(double.Parse(rollField.Text!), Is.EqualTo(30).Within(2));
                viewport.SelectedIndex = 0;
                window.UpdateLayout();
                window.MouseUp(rolled, MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(double.Parse(rollField.Text!), Is.Zero);
                viewport.SelectedIndex = 1;
                window.UpdateLayout();


                start = Handle(LuminaireHandle.Roll);
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(rolled, RawInputModifiers.LeftMouseButton);
                orbit.StopInteraction();
                window.MouseUp(rolled, MouseButton.Left);
                Assert.That(window.Lights[0], Is.SameAs(original));
                Assert.That(double.Parse(rollField.Text!), Is.Zero);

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
                Assert.That(double.Parse(rollField.Text!), Is.Zero);
                window.Select(0);
                Assert.That(double.Parse(rollField.Text!), Is.EqualTo(45));
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(double.Parse(rollField.Text!), Is.Zero);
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
            var parsed = IesPhotometryReader.ParseModel(await File.ReadAllTextAsync(iesPath, timeout.Token), "model.ies");
            var catalog = new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(catalogPath));
            await catalog.Import(parsed.Name, parsed.Manufacturer, parsed.Distribution);
            var adapter = new JsonProjectFile();
            var window = new EditorWindow(adapter, catalog);
            window.Show();
            try
            {
                while (!((Control)window.Content!).IsEnabled)
                    await Task.Delay(5, timeout.Token);

                var viewport = ((Grid)window.Content!).Children.OfType<TabControl>().Single();
                var place = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Разместить на плане"));
                var apply = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Применить"));
                var calculate = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Рассчитать"));
                var roll = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireRoll");
                var height = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "LuminaireHeight");
                var ceiling = window.GetVisualDescendants().OfType<CheckBox>()
                    .Single(box => Equals(box.Content, "У потолка"));
                var initialCount = window.Lights.Count;
                for (var index = 0; index < 2; index++)
                {
                    viewport.SelectedIndex = 1;
                    place.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.That(viewport.SelectedIndex, Is.Zero);
                    window.UpdateLayout();
                    var plan = viewport.GetVisualDescendants().OfType<SceneView>().Single();
                    var point = plan.TranslatePoint(plan.Marker(window.Lights[index]), window)!.Value;
                    window.MouseDown(point, MouseButton.Left);
                    window.MouseUp(point, MouseButton.Left);
                    Assert.That(window.Selected, Is.EqualTo(initialCount + index));

                    ceiling.IsChecked = false;
                    height.Text = (index + 1).ToString();
                    roll.Text = (30 + index * 45).ToString();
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
                var project = new LightingProject(window.Room, window.Lights.ToArray());
                var projectPath = Path.Combine(directory.FullName, "portable.json");
                await adapter.SaveAsync(projectPath, project);
                File.Delete(iesPath);
                File.Delete(catalogPath);
                await using var stream = File.OpenRead(projectPath);
                var reopened = await adapter.ReadAsync(stream);
                Assert.That(reopened.Lights.Select(light => light.Placement),
                    Is.EqualTo(project.Lights.Select(light => light.Placement)));
                var reopenedMap = Illuminance.Calculate(reopened.Room, reopened.Lights, timeout.Token);
                for (var x = 0; x < Illuminance.Columns; x++)
                for (var y = 0; y < Illuminance.Rows; y++)
                    Assert.That(reopenedMap[x, y], Is.EqualTo(originalMap[x, y]).Within(1e-6));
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
