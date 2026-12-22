using System.Text;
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
using SkiaSharp;

namespace IlluminariumNG.Tests;

public class PlanUnderlayEditorTests
{
    private sealed class StubReader(bool fail = false) : IPlanUnderlayReader
    {
        public Task<UnderlayDrawing> ReadAsync(Stream stream, CancellationToken cancellation = default) => fail
            ? Task.FromException<UnderlayDrawing>(new FormatException("Повреждённый DXF"))
            : Task.FromResult(new UnderlayDrawing([new UnderlayLine(new(0, 0), new(1000, 0))],
                UnderlayUnits.Millimeters, ["Пропущен объект"]));
    }

    private static Button FindButton(Window window, string text) => window.GetVisualDescendants().OfType<Button>()
        .Single(button => Equals(button.Content, text));

    [Test]
    public async Task ClosingDistantOutlinePreservesPlanCamera()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        await session.Dispatch(() =>
        {
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            window.Show();
            try
            {
                var underlay = new PlanUnderlay([new UnderlayLine(new(1000, 2000), new(1010, 2000))]);
                window.ShowProject(new LightingProject(null, []) { Underlay = underlay });
                window.UpdateLayout();
                var plan = window.GetVisualDescendants().OfType<SceneView>().Single();
                plan.FitUnderlay();
                var before = plan.Project(1005, 2000);
                Assert.That(window.ApplyOutline([new(1000, 2000), new(1010, 2000), new(1010, 2002)], null), Is.True);
                var after = plan.Project(1005, 2000);
                Assert.That(after.X, Is.EqualTo(before.X).Within(0.001));
                Assert.That(after.Y, Is.EqualTo(before.Y).Within(0.001));
                var edit = window.GetVisualDescendants().OfType<Menu>().Single().Items.OfType<MenuItem>()
                    .Single(item => Equals(item.Header, "Правка"));
                edit.Items.OfType<MenuItem>().Single().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var undone = plan.Project(1005, 2000);
                Assert.That(undone.X, Is.EqualTo(before.X).Within(0.001));
                Assert.That(undone.Y, Is.EqualTo(before.Y).Within(0.001));
            }
            finally
            {
                window.Hide();
            }
        }, CancellationToken.None);
    }

    [Test]
    public async Task ZoomKeepsDistantFittedUnderlayCentered()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        await session.Dispatch(() =>
        {
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            window.Show();
            try
            {
                var underlay = new PlanUnderlay([new UnderlayLine(new(1000, 2000), new(1010, 2000))]);
                window.ShowProject(new LightingProject(null, []) { Underlay = underlay });
                window.UpdateLayout();
                var plan = window.GetVisualDescendants().OfType<SceneView>().Single();
                plan.FitUnderlay();
                var before = plan.Project(1005, 2000);
                var point = plan.TranslatePoint(before, window)!.Value;
                window.MouseWheel(point, new Vector(0, 1), RawInputModifiers.None);
                var after = plan.Project(1005, 2000);
                Assert.That(after.X, Is.EqualTo(before.X).Within(0.001));
                Assert.That(after.Y, Is.EqualTo(before.Y).Within(0.001));
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Test]
    public async Task UnitDialogRequiresSelectionAndCancellationPreservesProject()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        await session.Dispatch(async () =>
        {
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            window.Show();
            try
            {
                var underlay = new PlanUnderlay([new UnderlayLine(new(0, 0), new(1, 0))]);
                window.ShowProject(new LightingProject(new Room(4, 4), []) { Underlay = underlay });
                var choice = window.ChooseUnderlayUnits(new([new UnderlayLine(new(0, 0), new(1, 0))], null, ["неизвестный объект"]));
                var dialog = window.OwnedWindows.Single();
                Assert.That(FindButton(dialog, "Загрузить").IsEnabled, Is.False);
                Assert.That(dialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text!.Contains("неизвестный объект")), Is.True);
                FindButton(dialog, "Отмена").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(await choice, Is.Null);
                Assert.That(window.Underlay, Is.SameAs(underlay));
                Assert.That(window.Title, Does.Not.EndWith("*"));
                var confirmed = window.ChooseUnderlayUnits(new([new UnderlayLine(new(0, 0), new(1, 0))], null, []));
                dialog = window.OwnedWindows.Single();
                dialog.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = 1;
                Assert.That(FindButton(dialog, "Загрузить").IsEnabled, Is.True);
                FindButton(dialog, "Загрузить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(await confirmed, Is.EqualTo(UnderlayUnits.Centimeters));
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Test]
    public async Task ImportConfirmationAndErrorPreserveOrReplaceProjectAtomically()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        await session.Dispatch(async () =>
        {
            var catalog = new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog());
            var window = new EditorWindow(new JsonProjectFile(), catalog, underlayReader: new StubReader());
            window.Show();
            try
            {
                var original = new PlanUnderlay([new UnderlayLine(new(0, 0), new(2, 0))]);
                window.ShowProject(new LightingProject(new Room(4, 4), []) { Underlay = original });
                var pending = window.LoadUnderlayStream(Stream.Null);
                var dialog = window.OwnedWindows.Single();
                FindButton(dialog, "Отмена").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await pending;
                Assert.That(window.Underlay, Is.SameAs(original));
                Assert.That(window.Title, Does.Not.EndWith("*"));
                var editMenu = window.GetVisualDescendants().OfType<Menu>().Single().Items.OfType<MenuItem>()
                    .Single(item => Equals(item.Header, "Правка"));
                Assert.That(editMenu.Items.OfType<MenuItem>().Single().IsEnabled, Is.False);
                pending = window.LoadUnderlayStream(Stream.Null);
                dialog = window.OwnedWindows.Single();
                FindButton(dialog, "Загрузить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await pending;
                Assert.That(((UnderlayLine)window.Underlay!.Primitives.Single()).End.X, Is.EqualTo(1).Within(1e-9));
                Assert.That(window.Title, Does.EndWith("*"));
            }
            finally
            {
                window.Close();
            }

            var failing = new EditorWindow(new JsonProjectFile(), catalog, underlayReader: new StubReader(true));
            failing.Show();
            try
            {
                var original = new PlanUnderlay([new UnderlayLine(new(0, 0), new(2, 0))]);
                failing.ShowProject(new LightingProject(new Room(4, 4), []) { Underlay = original });
                Assert.ThrowsAsync<FormatException>(async () => await failing.LoadUnderlayStream(Stream.Null));
                Assert.That(failing.Underlay, Is.SameAs(original));
                Assert.That(failing.Title, Does.Not.EndWith("*"));
            }
            finally
            {
                failing.Close();
            }
        }, CancellationToken.None);
    }

    [Test]
    public async Task ImportStartsEmptyAndNewContourCreatesRoom()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        await session.Dispatch(async () =>
        {
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()), underlayReader: new StubReader());
            window.Show();
            try
            {
                Assert.That(window.Lights, Has.Count.EqualTo(3));
                var import = window.LoadUnderlayStream(Stream.Null);
                FindButton(window.OwnedWindows.Single(), "Загрузить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await import;
                Assert.That(window.RoomOrNull, Is.Null);
                Assert.That(window.Lights, Is.Empty);
                Assert.That(FindButton(window, "Рассчитать").IsEnabled, Is.False);
                var viewport = window.GetVisualDescendants().OfType<TabControl>().Single();
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                Assert.That(window.CaptureRenderedFrame(), Is.Not.Null);
                viewport.SelectedIndex = 0;
                window.UpdateLayout();
                var plan = viewport.GetVisualDescendants().OfType<SceneView>().Single();
                var checks = window.GetVisualDescendants().OfType<CheckBox>().ToArray();
                checks.Single(c => Equals(c.Content, "Сетка 0,25 м")).IsChecked = false;
                checks.Single(c => Equals(c.Content, "Точки геометрии")).IsChecked = false;
                FindButton(window, "Новый контур").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var draftPoint = plan.TranslatePoint(plan.Project(0.1, 0), window)!.Value;
                window.MouseDown(draftPoint, MouseButton.Left);
                window.MouseUp(draftPoint, MouseButton.Left);
                FindButton(window, "Отменить инструмент").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.RoomOrNull, Is.Null);
                Assert.That(window.Underlay, Is.Not.Null);
                FindButton(window, "Новый контур").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                foreach (var p in new[] { plan.Project(0.1, 0), plan.Project(0.9, 0), plan.Project(0.5, 0.15) })
                {
                    var point = plan.TranslatePoint(p, window)!.Value;
                    window.MouseDown(point, MouseButton.Left);
                    window.MouseUp(point, MouseButton.Left);
                }

                FindButton(window, "Замкнуть").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.RoomOrNull, Is.Not.Null);
                Assert.That(window.RoomOrNull!.Vertices, Has.Count.EqualTo(3));
                Assert.That(FindButton(window, "Рассчитать").IsEnabled, Is.True);
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                var orbit = viewport.GetVisualDescendants().OfType<SceneView>().Single();
                var room = window.RoomOrNull!;
                var visibleWall = Enumerable.Range(0, room.Vertices.Count)
                    .Select(i => (Id: room.WallIds[i], Span: room.Wall(i)))
                    .Select(wall => (wall.Id, Point: orbit.Project((wall.Span.Start.X + wall.Span.End.X) / 2,
                        (wall.Span.Start.Y + wall.Span.End.Y) / 2, room.Height / 2)))
                    .First(wall => orbit.MaterialSurfaceAt(wall.Point) == wall.Id);
                Assert.That(MaterialSurfaceSelectionTests.Pixel(window, orbit, visibleWall.Point), Is.EqualTo(new SKColor(0x23, 0x36, 0x46)));
                var editMenu = window.GetVisualDescendants().OfType<Menu>().Single().Items.OfType<MenuItem>()
                    .Single(item => Equals(item.Header, "Правка"));
                var undo = editMenu.Items.OfType<MenuItem>().Single();
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.RoomOrNull, Is.Null);
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.RoomOrNull, Is.Not.Null);
                Assert.That(window.Lights, Has.Count.EqualTo(3));
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                    dialog.Close();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Test]
    public async Task InvalidEmptyProjectPreservesSceneMapAndSavePath()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        var savedPath = Path.Combine(Path.GetTempPath(), $"underlay-existing-{Guid.NewGuid():N}.lighting.json");
        var invalidPath = Path.Combine(Path.GetTempPath(), $"underlay-invalid-{Guid.NewGuid():N}.lighting.json");
        try
        {
            await session.Dispatch(async () =>
            {
                var window = new EditorWindow(new JsonProjectFile(),
                    new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
                window.Show();
                try
                {
                    var underlay = new PlanUnderlay([new UnderlayLine(new(0, 0), new(2, 0))]);
                    var room = new Room(4, 4);
                    window.ShowProject(new LightingProject(room, []) { Underlay = underlay });
                    Assert.That(await window.SaveProjectToPath(savedPath), Is.True);
                    var grid = new CalculationGrid(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), 1, 1, 1, 1);
                    var values = new double[,] { { 12 } };
                    window.IlluminanceMap.Show(grid, new(values, values, values));
                    using var valid = new MemoryStream();
                    await JsonProjectFile.WriteAsync(valid, new LightingProject(null, []));
                    var json = Encoding.UTF8.GetString(valid.ToArray()).Replace("\"lights\": []", "\"lights\": [null]");
                    using var malformed = new MemoryStream(Encoding.UTF8.GetBytes(json));

                    Assert.ThrowsAsync<FormatException>(async () => await window.OpenProjectStream(malformed, invalidPath));
                    Assert.That(window.RoomOrNull, Is.SameAs(room));
                    Assert.That(window.Underlay, Is.SameAs(underlay));
                    Assert.That(window.IlluminanceMap.Grid, Is.SameAs(grid));
                    Assert.That(window.IlluminanceMap.Values, Is.SameAs(values));
                    Assert.That(window.Title, Does.Contain(Path.GetFileName(savedPath)));
                    Assert.That(await window.SaveProject(false), Is.True);
                    Assert.That(File.Exists(invalidPath), Is.False);
                    await using var saved = File.OpenRead(savedPath);
                    Assert.That((await new JsonProjectFile().ReadAsync(saved)).Room, Is.Not.Null);
                }
                finally
                {
                    window.Close();
                }
            }, CancellationToken.None);
        }
        finally
        {
            File.Delete(savedPath);
            File.Delete(invalidPath);
        }
    }

    [Test]
    public async Task SettingsAndVisibilityControlPlanAndFit()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        await session.Dispatch(() =>
        {
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            window.Show();
            try
            {
                var underlay = new PlanUnderlay([new UnderlayLine(new(5, 1.3), new(6, 1.3))]);
                window.ShowProject(new LightingProject(new Room(4, 4), []) { Underlay = underlay });
                window.UpdateLayout();
                var viewport = window.GetVisualDescendants().OfType<TabControl>().Single();
                var plan = viewport.GetVisualDescendants().OfType<SceneView>().Single();
                plan.FitScene();
                var point = plan.Project(5.5, 1.3);
                Assert.That(point.X, Is.InRange(0, plan.Bounds.Width));
                Assert.That(point.Y, Is.InRange(0, plan.Bounds.Height));
                plan.FitUnderlay();
                point = plan.Project(5.5, 1.3);
                Assert.That(point.X, Is.EqualTo(plan.Bounds.Width / 2).Within(1));
                Assert.That(point.Y, Is.EqualTo(plan.Bounds.Height / 2).Within(1));
                var visible = MaterialSurfaceSelectionTests.Pixel(window, plan, point);
                var checkbox = window.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "UnderlayVisible");
                checkbox.IsChecked = false;
                var hidden = MaterialSurfaceSelectionTests.Pixel(window, plan, point);
                Assert.That(hidden, Is.Not.EqualTo(visible));
                checkbox.IsChecked = true;
                window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "UnderlayX").Text = "2";
                window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "UnderlayRotation").Text = "90";
                FindButton(window, "Применить положение").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.Underlay!.Transform(new(1, 0)).X, Is.EqualTo(2).Within(1e-9));
                Assert.That(window.Underlay!.Transform(new(1, 0)).Y, Is.EqualTo(1).Within(1e-9));
                var accepted = window.Underlay;
                window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "UnderlayX").Text = "NaN";
                FindButton(window, "Применить положение").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.Underlay, Is.SameAs(accepted));
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Test]
    public async Task UnderlayShowsInsideAndOutsideRoomDuringOutlineEditingButNotIn3D()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        await session.Dispatch(() =>
        {
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            window.Show();
            try
            {
                var underlay = new PlanUnderlay([new UnderlayLine(new(1, 1.3), new(3, 1.3)),
                    new UnderlayLine(new(5, 1.3), new(6, 1.3))]);
                window.ShowProject(new LightingProject(new Room(4, 4), []) { Underlay = underlay });
                window.UpdateLayout();
                var viewport = window.GetVisualDescendants().OfType<TabControl>().Single();
                var plan = viewport.GetVisualDescendants().OfType<SceneView>().Single();
                plan.FitScene();
                FindButton(window, "Новый контур").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var inside = plan.Project(2, 1.3);
                var outside = plan.Project(5.5, 1.3);
                var beforeZoom = plan.Project(6, 1.3).X - plan.Project(5, 1.3).X;
                window.MouseWheel(plan.TranslatePoint(inside, window)!.Value, new Vector(0, 1), RawInputModifiers.None);
                Assert.That(plan.Project(6, 1.3).X - plan.Project(5, 1.3).X, Is.GreaterThan(beforeZoom));
                inside = plan.Project(2, 1.3);
                outside = plan.Project(5.5, 1.3);
                var insideVisible = MaterialSurfaceSelectionTests.Pixel(window, plan, inside);
                var outsideVisible = MaterialSurfaceSelectionTests.Pixel(window, plan, outside);
                var checkbox = window.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "UnderlayVisible");
                checkbox.IsChecked = false;
                Assert.That(MaterialSurfaceSelectionTests.Pixel(window, plan, inside), Is.Not.EqualTo(insideVisible));
                Assert.That(MaterialSurfaceSelectionTests.Pixel(window, plan, outside), Is.Not.EqualTo(outsideVisible));
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                var orbit = viewport.GetVisualDescendants().OfType<SceneView>().Single();
                var sample = orbit.Project(2, 1.3);
                var hidden = MaterialSurfaceSelectionTests.Pixel(window, orbit, sample);
                checkbox.IsChecked = true;
                Assert.That(MaterialSurfaceSelectionTests.Pixel(window, orbit, sample), Is.EqualTo(hidden));
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }
}
