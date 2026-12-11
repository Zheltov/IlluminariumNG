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

public class MaterialDragTests
{
    private static readonly string[] CameraTools = ["Выбор", "Орбита", "Панорама"];

    [Test]
    public async Task CeilingIsCulledFromAboveAndAcceptsDropsFromBelowInEveryMode()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(() =>
        {
            var room = new Room(8, 6);
            var window = new EditorWindow(new JsonProjectFile(), new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            window.ShowProject(new(room, []));
            window.Show();
            try
            {
                var modes = Find<ListBox>(window, "WorkMode");
                modes.SelectedItem = modes.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Materials));
                MaterialSurfaceSelectionTests.Viewport(window).SelectedIndex = 1;
                window.UpdateLayout();
                var orbit = MaterialSurfaceSelectionTests.ActiveView(window);
                var sample = new CatalogMaterial("Краска", new(0.1, 0.2, 0.3));
                var data = Data(window, sample);
                var floorPoint = orbit.Project(4, 3);
                Assert.That(orbit.MaterialSurfaceAt(floorPoint), Is.EqualTo(PhysicalSurfaces.Floor));
                Raise(orbit, DragDrop.DropEvent, data, floorPoint);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Floor));
                var title = window.Title;
                var toHorizon = -Math.Atan2(0.52, 0.8) / 0.013;
                MaterialSurfaceSelectionTests.OrbitVertically(window, orbit, toHorizon);
                Assert.That(orbit.MaterialSurfaceAt(orbit.Project(4, 3, room.Height)), Is.Not.EqualTo(PhysicalSurfaces.Ceiling));
                MaterialSurfaceSelectionTests.OrbitVertically(window, orbit, -100);
                var ceiling = orbit.Project(4, 3, room.Height);
                Assert.That(orbit.MaterialSurfaceAt(ceiling), Is.EqualTo(PhysicalSurfaces.Ceiling));
                var unselected = MaterialSurfaceSelectionTests.Pixel(window, orbit, ceiling);
                Raise(orbit, DragDrop.DragOverEvent, data, ceiling);
                Assert.That(orbit.MaterialDragTarget, Is.EqualTo(PhysicalSurfaces.Ceiling));
                Assert.That(MaterialSurfaceSelectionTests.Pixel(window, orbit, ceiling), Is.Not.EqualTo(unselected));
                Raise(orbit, DragDrop.DropEvent, data, ceiling);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Ceiling));
                Assert.That(Find<ComboBox>(window, "MaterialSurfaces").SelectedItem!.ToString(), Does.Contain(sample.Name));
                var reference = orbit.Project(1, 2, room.Height);
                var selectedPixel = MaterialSurfaceSelectionTests.Pixel(window, orbit, ceiling);
                SkiaSharp.SKColor? unselectedPixel = null;
                foreach (var mode in new[] { EditorWorkMode.Geometry, EditorWorkMode.Luminaires, EditorWorkMode.Calculation, EditorWorkMode.Materials })
                {
                    modes.SelectedItem = modes.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, mode));
                    Assert.That(orbit.Project(1, 2, room.Height), Is.EqualTo(reference));
                    Assert.That(orbit.MaterialSurfaceAt(ceiling), Is.EqualTo(PhysicalSurfaces.Ceiling));
                    var pixel = MaterialSurfaceSelectionTests.Pixel(window, orbit, ceiling);
                    Assert.That(pixel, Is.Not.EqualTo(selectedPixel));
                    unselectedPixel ??= pixel;
                    Assert.That(pixel, Is.EqualTo(unselectedPixel));
                }

                Assert.That(window.SelectedMaterialSurface, Is.Null);
                Assert.That(window.Title, Is.EqualTo(title));
                var undo = window.GetVisualDescendants().OfType<Menu>().Single().Items.OfType<MenuItem>()
                    .Single(item => Equals(item.Header, "Правка")).Items.OfType<MenuItem>().Single();
                Assert.That(undo.IsEnabled, Is.True);
                MaterialSurfaceSelectionTests.OrbitVertically(window, orbit, 100 - toHorizon);
                floorPoint = orbit.Project(4, 3);
                data = Data(window, sample);
                Raise(orbit, DragDrop.DropEvent, data, floorPoint);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Floor));
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var surfaces = Find<ComboBox>(window, "MaterialSurfaces");
                Assert.That(surfaces.Items.Cast<object>().Single(item => item.ToString()!.StartsWith("Потолок", StringComparison.Ordinal)).ToString(),
                    Does.Contain("Без материала"));
            }
            finally
            {
                window.Hide();
            }

            return true;
        }, timeout.Token);
    }

    [Test]
    public async Task PreviewUsesVisibleFacesAndRestoresSelectionOnLeaveAndContextChanges()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(() =>
        {
            var room = new Room(8, 6);
            var partition = new Partition(new(1, 3.5), new(4, 3.5), 2.2) { Openings = [new(1.5, 1, 0, 1.8)] };
            var box = new BoxObstacle(new(4.5, 3.7), new(6, 5.3), 1.2);
            var window = new EditorWindow(new JsonProjectFile(), new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            window.ShowProject(new(room, []) { Elements = [partition, box] });
            window.Show();
            try
            {
                var modes = Find<ListBox>(window, "WorkMode");
                modes.SelectedItem = modes.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Materials));
                var viewport = MaterialSurfaceSelectionTests.Viewport(window);
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                var orbit = MaterialSurfaceSelectionTests.ActiveView(window);
                window.SelectMaterialSurface(PhysicalSurfaces.Floor);
                var floor = orbit.Project(2, 2);
                var obstacle = orbit.Project(5.3, 4.5, 1.2);
                var opening = orbit.Project(3, 3.5, 0.7);
                var floorSelected = MaterialSurfaceSelectionTests.Pixel(window, orbit, floor);
                var boxBefore = MaterialSurfaceSelectionTests.Pixel(window, orbit, obstacle);
                var data = Data(window, new("Краска", new(0.1, 0.2, 0.3)));
                var camera = orbit.Project(1, 2);
                var entering = new DragEventArgs(DragDrop.DragEnterEvent, data, orbit, obstacle, KeyModifiers.None);
                orbit.RaiseEvent(entering);
                Assert.That(entering.DragEffects, Is.EqualTo(DragDropEffects.Copy));
                foreach (var tool in CameraTools)
                {
                    SceneViewportTests.ChooseCameraTool(window, tool);
                    Raise(orbit, DragDrop.DragOverEvent, data, obstacle);
                    Assert.That(orbit.MaterialDragTarget, Is.EqualTo(box.SurfaceId));
                    Assert.That(MaterialSurfaceSelectionTests.Pixel(window, orbit, obstacle), Is.Not.EqualTo(boxBefore));
                    Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Floor));
                    Assert.That(orbit.Project(1, 2), Is.EqualTo(camera));
                    Raise(orbit, DragDrop.DragLeaveEvent, data, obstacle);
                    Assert.That(orbit.MaterialDragTarget, Is.Null);
                    Assert.That(MaterialSurfaceSelectionTests.Pixel(window, orbit, floor), Is.EqualTo(floorSelected));
                }

                Raise(orbit, DragDrop.DragOverEvent, data, opening);
                Assert.That(orbit.MaterialDragTarget, Is.EqualTo(PhysicalSurfaces.Floor));
                Raise(orbit, DragDrop.DragOverEvent, data, new Point(1, 1));
                Assert.That(orbit.MaterialDragTarget, Is.Null);
                var ceilingPoint = orbit.Project(4, 3, room.Height);
                Raise(orbit, DragDrop.DragOverEvent, data, ceilingPoint);
                Assert.That(orbit.MaterialDragTarget, Is.Not.EqualTo(PhysicalSurfaces.Ceiling));
                MaterialSurfaceSelectionTests.OrbitVertically(window, orbit, -150);
                ceilingPoint = orbit.Project(4, 3, room.Height);
                Raise(orbit, DragDrop.DragOverEvent, data, ceilingPoint);
                Assert.That(orbit.MaterialDragTarget, Is.EqualTo(PhysicalSurfaces.Ceiling));
                modes.SelectedIndex = 0;
                Assert.That(orbit.MaterialDragTarget, Is.Null);
            }
            finally
            {
                window.Hide();
            }

            return true;
        }, timeout.Token);
    }

    [Test]
    public async Task DropsShareMaterialSurviveRoundTripAndRejectStaleOrInvalidDrags()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var file = new JsonProjectFile();
            var room = new Room(8, 6);
            var window = new EditorWindow(file, new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            window.ShowProject(new(room, []));
            window.Show();
            try
            {
                var modes = Find<ListBox>(window, "WorkMode");
                modes.SelectedItem = modes.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Materials));
                var viewport = MaterialSurfaceSelectionTests.Viewport(window);
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                var orbit = MaterialSurfaceSelectionTests.ActiveView(window);
                var sample = new CatalogMaterial("Краска", new(0.1, 0.2, 0.3));
                var data = Data(window, sample);
                var first = orbit.Project(4, 0, 2.4);
                var second = orbit.Project(8, 3, 2.4);
                Raise(orbit, DragDrop.DragOverEvent, data, second);
                Raise(orbit, DragDrop.DropEvent, data, first);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(room.WallIds[0]));
                Raise(orbit, DragDrop.DropEvent, data, second);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(room.WallIds[1]));
                var path = Path.Combine(directory.FullName, "project.lighting.json");
                Assert.That(await window.SaveProjectToPath(path), Is.True);
                await using var stream = File.OpenRead(path);
                var project = await file.ReadAsync(stream);
                var imported = project.Materials.Definitions.Single();
                Assert.That(imported.Name, Is.EqualTo(sample.Name));
                Assert.That(imported.Reflectance, Is.EqualTo(sample.Reflectance));
                Assert.That(project.Materials.AssignedTo(room.WallIds[0]), Is.EqualTo(imported.Id));
                Assert.That(project.Materials.AssignedTo(room.WallIds[1]), Is.EqualTo(imported.Id));
                var reopened = new EditorWindow(file, new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
                reopened.ShowProject(project);
                reopened.Show();
                try
                {
                    var reopenedModes = Find<ListBox>(reopened, "WorkMode");
                    reopenedModes.SelectedItem = reopenedModes.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Materials));
                    Assert.That(Find<ComboBox>(reopened, "MaterialSurfaces").Items.Cast<object>().Count(item => item.ToString()!.Contains(sample.Name, StringComparison.Ordinal)), Is.EqualTo(2));
                }
                finally
                {
                    reopened.Hide();
                }

                var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
                window.KeyPress(Key.Z, modifier, PhysicalKey.Z, null);
                window.KeyRelease(Key.Z, modifier, PhysicalKey.Z, null);
                Assert.That(Find<ComboBox>(window, "MaterialSurfaces").Items.Cast<object>().Single(item => item.ToString()!.StartsWith("Стена 2", StringComparison.Ordinal))!.ToString(), Does.Contain("Без материала"));
                window.KeyPress(Key.Z, modifier, PhysicalKey.Z, null);
                window.KeyRelease(Key.Z, modifier, PhysicalKey.Z, null);
                Assert.That(Find<ComboBox>(window, "MaterialSurfaces").Items.Cast<object>().Single(item => item.ToString()!.StartsWith("Стена 1", StringComparison.Ordinal))!.ToString(), Does.Contain("Без материала"));
                window.ShowProject(project);
                data = Data(window, sample);
                window.SelectMaterialSurface(room.WallIds[0]);
                Raise(orbit, DragDrop.DropEvent, data, second);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(room.WallIds[1]));
                Assert.That(window.Title, Does.Not.EndWith("*"));
                Raise(orbit, DragDrop.DropEvent, data, new Point(1, 1));
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(room.WallIds[1]));
                Raise(orbit, DragDrop.DropEvent, Data(window, new("", default)), first);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(room.WallIds[1]));
                Assert.That(window.Title, Does.Not.EndWith("*"));
                viewport.SelectedIndex = 0;
                Raise(orbit, DragDrop.DropEvent, data, first);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(room.WallIds[1]));
                viewport.SelectedIndex = 1;
                data = Data(window, sample);
                modes.SelectedIndex = 0;
                Raise(orbit, DragDrop.DropEvent, data, first);
                modes.SelectedItem = modes.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Materials));
                Raise(orbit, DragDrop.DropEvent, data, first);
                Assert.That(window.SelectedMaterialSurface, Is.Null);
                Assert.That(window.Title, Does.Not.EndWith("*"));
                data = Data(window, sample);
                window.ShowProject(new(room, []));
                Raise(orbit, DragDrop.DropEvent, data, first);
                Assert.That(window.SelectedMaterialSurface, Is.Null);
                Assert.That(window.Title, Does.Not.EndWith("*"));
            }
            finally
            {
                window.Hide();
                directory.Delete(true);
            }

            return true;
        }, timeout.Token);
    }

    [Test]
    public async Task DragUsesSampleUnderPointerAndDropReevaluatesTarget()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(async () =>
        {
            var room = new Room(8, 6);
            var samples = new[] { new CatalogMaterial("Краска", new(0.1, 0.2, 0.3)), new CatalogMaterial("Краска", new(0.4, 0.5, 0.6)) };
            var window = new EditorWindow(new JsonProjectFile(), new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()),
                materialCatalog: new MaterialCatalogViewModel(new Store(samples)));
            window.ShowProject(new(room, []));
            window.Show();
            try
            {
                var modes = Find<ListBox>(window, "WorkMode");
                modes.SelectedItem = modes.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Materials));
                MaterialSurfaceSelectionTests.Viewport(window).SelectedIndex = 1;
                window.UpdateLayout();
                var list = Find<ListBox>(window, "MaterialSamples");
                while (list.Items.Count != 2)
                    await Task.Delay(5, timeout.Token);
                window.UpdateLayout();
                var orbit = MaterialSurfaceSelectionTests.ActiveView(window);
                var started = new TaskCompletionSource<IDataTransfer>(TaskCreationOptions.RunContinuationsAsynchronously);
                var finish = new TaskCompletionSource<DragDropEffects>(TaskCreationOptions.RunContinuationsAsynchronously);
                window.StartMaterialDrag = (_, data) =>
                {
                    started.TrySetResult(data);
                    return finish.Task;
                };
                var item = list.GetVisualDescendants().OfType<ListBoxItem>().First();
                var position = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;
                window.MouseDown(position, MouseButton.Left);
                window.MouseMove(position + new Vector(8, 0), RawInputModifiers.LeftMouseButton);
                var data = await started.Task.WaitAsync(timeout.Token);
                Assert.That(data.TryGetValue(EditorWindow.MaterialDragFormat)!.Sample, Is.EqualTo(samples[0]));
                Assert.That(data.TryGetText(), Is.EqualTo(data.TryGetValue(EditorWindow.MaterialDragFormat)!.Token));
                var nativeData = new DataTransfer();
                nativeData.Add(DataTransferItem.CreateText(data.TryGetText()));
                Assert.That(window.ResolveMaterialDrag(nativeData)?.Sample, Is.EqualTo(samples[0]));
                var firstWall = orbit.Project(4, 0, 2.4);
                var floor = orbit.Project(4, 3);
                var reference = orbit.Project(1, 2);
                foreach (var tool in CameraTools)
                {
                    SceneViewportTests.ChooseCameraTool(window, tool);
                    Raise(orbit, DragDrop.DragOverEvent, data, firstWall);
                    Assert.That(orbit.MaterialDragTarget, Is.EqualTo(room.WallIds[0]));
                    Assert.That(window.SelectedMaterialSurface, Is.Null);
                    Assert.That(orbit.Project(1, 2), Is.EqualTo(reference));
                }

                Raise(orbit, DragDrop.DropEvent, data, floor);
                Assert.That(orbit.MaterialDragTarget, Is.Null);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Floor));
                Assert.That(Find<ComboBox>(window, "MaterialSurfaces").SelectedItem!.ToString(), Does.Contain("Краска"));
                finish.SetResult(DragDropEffects.Copy);
                window.MouseUp(position, MouseButton.Left);
                await Task.Yield();

                started = new(TaskCreationOptions.RunContinuationsAsynchronously);
                finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
                item = list.GetVisualDescendants().OfType<ListBoxItem>().Last();
                position = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;
                window.MouseDown(position, MouseButton.Left);
                window.MouseMove(position + new Vector(8, 0), RawInputModifiers.LeftMouseButton);
                data = await started.Task.WaitAsync(timeout.Token);
                Assert.That(data.TryGetValue(EditorWindow.MaterialDragFormat)!.Sample, Is.EqualTo(samples[1]));
                Raise(orbit, DragDrop.DragOverEvent, data, firstWall);
                MaterialSurfaceSelectionTests.Viewport(window).SelectedIndex = 0;
                Assert.That(orbit.MaterialDragTarget, Is.Null);
                MaterialSurfaceSelectionTests.Viewport(window).SelectedIndex = 1;
                Raise(orbit, DragDrop.DropEvent, data, firstWall);
                Assert.That(window.SelectedMaterialSurface, Is.EqualTo(PhysicalSurfaces.Floor));
                finish.SetResult(DragDropEffects.None);
                window.MouseUp(position, MouseButton.Left);
            }
            finally
            {
                window.Hide();
            }

            return true;
        }, timeout.Token);
    }

    private static void Raise(SceneView view, RoutedEvent<DragEventArgs> type, IDataTransfer data, Point point) =>
        view.RaiseEvent(new DragEventArgs(type, data, view, point, KeyModifiers.None));

    private static DataTransfer Data(EditorWindow window, CatalogMaterial sample)
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(EditorWindow.MaterialDragFormat, window.CreateMaterialDrag(sample)));
        return data;
    }

    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private sealed class Store(CatalogMaterial[] samples) : IMaterialCatalogStore
    {
        public IReadOnlyList<CatalogMaterial> Load() => samples;
        public bool Add(CatalogMaterial material) => false;
    }
}
