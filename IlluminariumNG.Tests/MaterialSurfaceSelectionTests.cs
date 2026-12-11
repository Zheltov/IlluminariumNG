using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;
using SkiaSharp;

namespace IlluminariumNG.Tests;

public class MaterialSurfaceSelectionTests
{
    private static readonly string[] CameraNavigationTools = ["Орбита", "Панорама"];

    [Test]
    public async Task WallsAndCeilingJointsRemainVisibleAndSelectableFromBelow()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(() =>
        {
            var room = new Room(8, 6);
            var window = NewEditor();
            window.ShowProject(new(room, []));
            window.Show();
            try
            {
                OpenMaterials(window);
                Viewport(window).SelectedIndex = 1;
                window.UpdateLayout();
                var view = ActiveView(window);
                OrbitVertically(window, view, -150);
                var wall = view.Project(4, 0, 1.4);
                var ceiling = view.Project(4, 3, room.Height);
                Assert.That(view.MaterialSurfaceAt(wall), Is.EqualTo(room.WallIds[0]));
                Assert.That(view.MaterialSurfaceAt(ceiling), Is.EqualTo(PhysicalSurfaces.Ceiling));
                Assert.That(Pixel(window, view, wall), Is.Not.EqualTo(Pixel(window, view, ceiling)));
                var joint = view.Project(4, 0, room.Height);
                Assert.That(Pixel(window, view, joint), Is.Not.EqualTo(Pixel(window, view, wall)));
                Assert.That(Pixel(window, view, joint), Is.Not.EqualTo(Pixel(window, view, ceiling)));
                ClickAt(window, view, wall);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(room.WallIds[0]));
            }
            finally
            {
                window.Hide();
            }

            return true;
        }, timeout.Token);
    }
    [Test]
    public async Task SelectionAndCeilingFollowTheViewModeAndProject()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(() =>
        {
            var scene = new EditorScene(new Room(8, 6), []);
            Assert.That(scene.TrySetMaterial(null, "Белая матовая", new(0.9, 0.9, 0.9), out _), Is.True);
            var project = scene.SnapshotProject();
            var window = NewEditor();
            window.ShowProject(project);
            window.Show();
            try
            {
                var mode = Mode(window);
                OpenMaterials(window);
                var viewport = Viewport(window);
                var surfaces = Find<ComboBox>(window, "MaterialSurfaces");
                var materials = Find<ComboBox>(window, "MaterialAssignment");
                var assign = Find<Button>(window, "AssignMaterial");
                var undo = Undo(window);
                Assert.That(window.GetVisualDescendants().OfType<CheckBox>().Any(item => item.Name == "ShowMaterialCeiling"), Is.False);
                Assert.That(materials.IsEnabled, Is.False);

                Select(surfaces, "Потолок · Без материала");
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Ceiling));
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Потолок · Без материала"));

                window.SelectMaterialSurface(scene.Room.WallIds[0]);
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Стена 1 · Без материала"));
                window.SelectMaterialSurface(null);
                Assert.That(surfaces.SelectedItem, Is.Null);
                Assert.That(materials.IsEnabled, Is.False);
                Assert.That(assign.IsEnabled, Is.False);

                Assert.That(undo.IsEnabled, Is.False);
                Assert.That(window.Title, Does.Not.EndWith("*"));
                window.SelectMaterialSurface(PhysicalSurfaces.Ceiling);
                Select(materials, "Белая матовая");
                Click(assign);
                Assert.That(window.Title, Does.EndWith("*"));
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Потолок · Белая матовая"));
                Assert.That(materials.IsEnabled, Is.True);
                Assert.That(window.Title, Does.EndWith("*"));
                Assert.That(undo.IsEnabled, Is.True);
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Потолок · Без материала"));
                Assert.That(undo.IsEnabled, Is.False);

                viewport.SelectedIndex = 0;
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Потолок · Без материала"));
                viewport.SelectedIndex = 1;
                mode.SelectedIndex = 0;
                OpenMaterials(window);
                Assert.That(surfaces.SelectedItem, Is.Null);

                window.SelectMaterialSurface(PhysicalSurfaces.Ceiling);
                window.ShowProject(project);
                Assert.That(surfaces.SelectedItem, Is.Null);
            }
            finally
            {
                window.Hide();
            }

            return true;
        }, timeout.Token);
    }

    [Test]
    public async Task VisibleFacesUseTheirMaterialIdsAndOpeningsPassThrough()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(() =>
        {
            var room = new Room(8, 6);
            var partition = new Partition(new(1, 3.5), new(4, 3.5), 2.2) { Openings = [new(1.5, 1, 0, 1.8)] };
            var box = new BoxObstacle(new(4.5, 3.7), new(6, 5.3), 1.2);
            var window = NewEditor();
            window.ShowProject(new(room, [])
            {
                Elements = [new WallOpening(0, 1, 1, 0, 1.8), partition, box]
            });
            window.Show();
            try
            {
                OpenMaterials(window);
                Viewport(window).SelectedIndex = 1;
                window.UpdateLayout();
                var orbit = ActiveView(window);
                Assert.Multiple(() =>
                {
                    Assert.That(orbit.MaterialSurfaceAt(orbit.Project(1.5, 0, 2.4)), Is.EqualTo(room.WallIds[0]));
                    Assert.That(orbit.MaterialSurfaceAt(orbit.Project(8, 3, 2.4)), Is.EqualTo(room.WallIds[1]));
                    Assert.That(orbit.MaterialSurfaceAt(orbit.Project(1.5, 0, 1.4)), Is.Null);
                    Assert.That(orbit.MaterialSurfaceAt(orbit.Project(3, 3.5, 2.0)), Is.EqualTo(partition.SurfaceId));
                    Assert.That(orbit.MaterialSurfaceAt(orbit.Project(3, 3.5, 0.7)), Is.EqualTo(PhysicalSurfaces.Floor));
                    Assert.That(orbit.MaterialSurfaceAt(orbit.Project(5.3, 4.5, 1.2)), Is.EqualTo(box.SurfaceId));
                    Assert.That(orbit.MaterialSurfaceAt(orbit.Project(5.3, 5.3, 0.6)), Is.EqualTo(box.SurfaceId));
                });

                var center = InWindow(window, orbit, new Point(35, 45));
                foreach (var verticalDrag in new[] { 150, -300 })
                {
                    SceneViewportTests.ChooseCameraTool(window, "Орбита");
                    var end = center + new Vector(0, verticalDrag);
                    window.MouseDown(center, MouseButton.Left);
                    window.MouseMove(end, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(end, MouseButton.Left);
                    SceneViewportTests.ChooseCameraTool(window, "Выбор");
                    ClickAt(window, orbit, orbit.Project(5.3, 4.5, box.Height));
                    Assert.That(window.SelectedMaterialSurface, Is.EqualTo(box.SurfaceId));
                    ClickAt(window, orbit, orbit.Project(1.5, 0, 1.4));
                    Assert.That(window.SelectedMaterialSurface, Is.Not.EqualTo(room.WallIds[0]));
                }

                Assert.That(orbit.Project(0, 1).Y, Is.LessThan(orbit.Project(0, 0).Y));
                ClickAt(window, orbit, orbit.Project(4, 3, room.Height));
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Ceiling));

                SceneViewportTests.ChooseCameraTool(window, "Орбита");
                var restore = center + new Vector(0, (Math.Atan2(0.52, 0.8) + 4 * Math.PI / 9) / 0.013);
                window.MouseDown(center, MouseButton.Left);
                window.MouseMove(restore, RawInputModifiers.LeftMouseButton);
                window.MouseUp(restore, MouseButton.Left);
                SceneViewportTests.ChooseCameraTool(window, "Выбор");

                window.ShowProject(new(room, []) { Elements = [partition] });
                Assert.That(orbit.MaterialSurfaceAt(orbit.Project(5.3, 4.5, 1.2)), Is.EqualTo(PhysicalSurfaces.Floor));

                room = new Room([new(0, 0), new(8, 0), new(8, 3), new(4, 3), new(4, 6), new(0, 6)], 2.8);
                window.ShowProject(new(room, []));
                var ceiling = orbit.Project(2, 2, room.Height);
                var notch = orbit.Project(6, 4.5, room.Height);
                var withoutCeiling = orbit.MaterialSurfaceAt(ceiling);
                Assert.That(withoutCeiling, Is.Not.EqualTo(PhysicalSurfaces.Ceiling));
                OrbitVertically(window, orbit, -150);
                ceiling = orbit.Project(2, 2, room.Height);
                notch = orbit.Project(6, 4.5, room.Height);
                Assert.That(orbit.MaterialSurfaceAt(ceiling), Is.EqualTo(PhysicalSurfaces.Ceiling));
                Assert.That(orbit.MaterialSurfaceAt(notch), Is.Not.EqualTo(PhysicalSurfaces.Ceiling));
            }
            finally
            {
                window.Hide();
            }

            return true;
        }, timeout.Token);
    }

    [Test]
    public async Task HighlightFollowsTheCameraAndStaysVisibleThroughTheCalculationMap()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var room = new Room(8, 6);
            var box = new BoxObstacle(new(4.5, 3.7), new(6, 5.3), 1.2);
            var window = NewEditor();
            window.ShowProject(new(room, []) { Elements = [box] });
            window.Show();
            try
            {
                OpenMaterials(window);
                Viewport(window).SelectedIndex = 1;
                window.UpdateLayout();
                var orbit = ActiveView(window);
                var surfaces = Find<ComboBox>(window, "MaterialSurfaces");
                var calculate = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Рассчитать"));
                Click(calculate);
                while (window.Result is null)
                    await Task.Delay(5, timeout.Token);
                window.UpdateLayout();
                var floorPoint = orbit.Project(2.43, 3.18);
                var obstaclePoint = orbit.Project(5.3, 4.5, 1.2);
                var floorBefore = Pixel(window, orbit, floorPoint);
                var boxBefore = Pixel(window, orbit, obstaclePoint);
                Assert.That(floorBefore, Is.EqualTo(new SKColor(0x30, 0x3F, 0x79)));

                Select(surfaces, "Пол · Без материала");
                Assert.That(Pixel(window, orbit, floorPoint), Is.Not.EqualTo(floorBefore));
                Assert.That(Pixel(window, orbit, obstaclePoint), Is.EqualTo(boxBefore));

                var hiddenWall = orbit.Project(4, 6, 2.4);
                var before = Pixel(window, orbit, hiddenWall);
                Select(surfaces, "Стена 3 · Без материала");
                Assert.That(Pixel(window, orbit, hiddenWall), Is.EqualTo(before));
                SceneViewportTests.ChooseCameraTool(window, "Орбита");
                var start = InWindow(window, orbit, new Point(25, 25));
                var end = start + new Vector(Math.PI / 0.013, 0);
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(end, RawInputModifiers.LeftMouseButton);
                window.MouseUp(end, MouseButton.Left);
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Стена 3 · Без материала"));
                var exposedWall = orbit.Project(4, 6, 2.4);
                Assert.That(orbit.MaterialSurfaceAt(exposedWall), Is.EqualTo(room.WallIds[2]));
                Assert.That(Pixel(window, orbit, exposedWall), Is.EqualTo(new SKColor(0x37, 0x6D, 0x64)));
            }
            finally
            {
                window.Hide();
            }

            return true;
        }, timeout.Token);
    }

    [Test]
    public async Task ClicksSelectAndDragOrCaptureLossPreserveTheExpectedSelection()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(() =>
        {
            var room = new Room(8, 6);
            var window = NewEditor();
            window.ShowProject(new(room, []));
            window.Show();
            try
            {
                OpenMaterials(window);
                var viewport = Viewport(window);
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                var orbit = ActiveView(window);
                var surfaces = Find<ComboBox>(window, "MaterialSurfaces");
                var assignments = Find<ComboBox>(window, "MaterialAssignment");
                var floor = InWindow(window, orbit, orbit.Project(4, 3));
                var wall = InWindow(window, orbit, orbit.Project(4, 0, 2.4));
                var cameraReference = orbit.Project(1, 2);
                window.MouseDown(floor, MouseButton.Left);
                window.MouseMove(floor + new Vector(2, 1), RawInputModifiers.LeftMouseButton);
                window.MouseUp(floor + new Vector(2, 1), MouseButton.Left);
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Пол · Без материала"));
                Assert.That(Point.Distance(orbit.Project(1, 2), cameraReference), Is.LessThan(0.5));

                window.MouseDown(wall, MouseButton.Left);
                window.MouseMove(wall + new Vector(30, 0), RawInputModifiers.LeftMouseButton);
                window.MouseUp(wall + new Vector(30, 0), MouseButton.Left);
                Assert.That(orbit.Project(1, 2), Is.EqualTo(cameraReference));
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Floor));

                foreach (var tool in CameraNavigationTools)
                {
                    SceneViewportTests.ChooseCameraTool(window, tool);
                    window.MouseDown(wall, MouseButton.Left);
                    window.MouseMove(wall + new Vector(30, 0), RawInputModifiers.LeftMouseButton);
                    Assert.That(Point.Distance(orbit.Project(1, 2), cameraReference), Is.GreaterThan(5));
                    window.MouseMove(wall, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(wall, MouseButton.Left);
                    Assert.That(Point.Distance(orbit.Project(1, 2), cameraReference), Is.LessThan(0.5));
                    Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Floor));
                }

                SceneViewportTests.ChooseCameraTool(window, "Выбор");
                window.MouseDown(wall, MouseButton.Left);
                viewport.SelectedIndex = 0;
                window.UpdateLayout();
                window.MouseUp(wall, MouseButton.Left);
                var plan = ActiveView(window);
                ClickAt(window, plan, plan.Project(4, 3));
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Floor));
                viewport.SelectedIndex = 1;
                window.UpdateLayout();

                window.MouseDown(wall, MouseButton.Left);
                Mode(window).SelectedIndex = 0;
                window.UpdateLayout();
                window.MouseUp(wall, MouseButton.Left);
                ClickAt(window, orbit, orbit.Project(4, 0, 2.4));
                OpenMaterials(window);
                Assert.That(surfaces.SelectedItem, Is.Null);

                var zoomPoint = orbit.Project(4, 0, 2.4);
                window.MouseWheel(InWindow(window, orbit, zoomPoint), new Vector(0, 1), RawInputModifiers.None);
                Assert.That(Point.Distance(orbit.Project(4, 0, 2.4), zoomPoint), Is.GreaterThan(5));
                window.Width += 120;
                window.Height += 80;
                window.UpdateLayout();
                ClickAt(window, orbit, orbit.Project(4, 0, 2.4));
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Стена 1 · Без материала"));
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(room.WallIds[0]));
                Assert.That(assignments.IsEnabled, Is.True);

                ClickAt(window, orbit, new Point(10, 10));
                Assert.That(surfaces.SelectedItem, Is.Null);
                Assert.That(assignments.IsEnabled, Is.False);
                Assert.That(Undo(window).IsEnabled, Is.False);
            }
            finally
            {
                window.Hide();
            }

            return true;
        }, timeout.Token);
    }

    private static EditorWindow NewEditor() =>
        new(new JsonProjectFile(), new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));

    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static ListBox Mode(Window window) => Find<ListBox>(window, "WorkMode");

    private static void OpenMaterials(Window window)
    {
        var mode = Mode(window);
        mode.SelectedItem = mode.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Materials));
        window.UpdateLayout();
    }

    internal static TabControl Viewport(Window window) =>
        ((Grid)window.Content!).GetVisualDescendants().OfType<TabControl>().Single();

    internal static SceneView ActiveView(Window window) => Viewport(window).GetVisualDescendants().OfType<SceneView>().Single();

    private static Point InWindow(Window window, SceneView view, Point point) => view.TranslatePoint(point, window)!.Value;

    internal static void OrbitVertically(Window window, SceneView view, double pixels)
    {
        SceneViewportTests.ChooseCameraTool(window, "Орбита");
        var start = InWindow(window, view, new Point(25, 25));
        var end = start + new Vector(0, pixels);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        SceneViewportTests.ChooseCameraTool(window, "Выбор");
    }

    internal static void ClickAt(Window window, SceneView view, Point point)
    {
        var position = InWindow(window, view, point);
        window.MouseDown(position, MouseButton.Left);
        window.MouseUp(position, MouseButton.Left);
    }

    internal static SKColor Pixel(Window window, Control view, Point point)
    {
        using var frame = window.CaptureRenderedFrame()!;
        using var stream = new MemoryStream();
        frame.Save(stream, new PngBitmapEncoderOptions());
        stream.Position = 0;
        using var bitmap = SKBitmap.Decode(stream);
        var position = view.TranslatePoint(point, window)!.Value * window.RenderScaling;
        return bitmap.GetPixel((int)position.X, (int)position.Y);
    }

    private static MenuItem Undo(Window window) =>
        window.GetVisualDescendants().OfType<Menu>().Single().Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, "Правка")).Items.OfType<MenuItem>().Single();

    private static void Select(ComboBox selector, string label) =>
        selector.SelectedItem = selector.Items.Single(item => item?.ToString() == label);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
