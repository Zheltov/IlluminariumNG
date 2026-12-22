using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class ProjectMaterialEditorTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task AssignsSharedMaterialsUndoesAndReopensProject(bool selectIn3D)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var projectFile = new JsonProjectFile();
            var catalog = new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "catalog.db")));
            var window = new EditorWindow(projectFile, catalog);
            var reopened = new EditorWindow(projectFile, catalog);
            window.Show();
            try
            {
                static T Find<T>(Window owner, string name) where T : Control
                {
                    return owner.GetVisualDescendants().OfType<T>().Single(view => view.Name == name);
                }

                static void Click(Window owner, string name)
                {
                    Find<Button>(owner, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                static void Select(ComboBox selector, string item)
                {
                    selector.SelectedItem = selector.Items.Cast<object>().Single(value => value.ToString() == item);
                }

                static void OpenMaterials(Window owner)
                {
                    var tabs = Find<ListBox>(owner, "WorkMode");
                    var tab = tabs.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Materials));
                    var position = tab.TranslatePoint(new Point(tab.Bounds.Width, tab.Bounds.Height), tabs);
                    Assert.That(position.HasValue, Is.True);
                    Assert.That(position!.Value.X, Is.LessThanOrEqualTo(tabs.Bounds.Width + 0.5));
                    tabs.SelectedItem = tab;
                    owner.UpdateLayout();
                }

                var scene = new EditorScene(new Room(8, 6), []);
                Assert.That(scene.TrySetMaterial(null, "Васильковая краска", new(0.1, 0.25, 0.85), out _), Is.True);
                Assert.That(scene.TrySetMaterial(null, "Белая матовая", new(1, 0.95, 0.9), out _), Is.True);
                window.ShowProject(scene.SnapshotProject() with
                {
                    Elements =
                    [
                        new WallOpening(0, 1, 1, 0, 2),
                        new Partition(new(1, 2), new(3, 2), 2),
                        new BoxObstacle(new(4, 3), new(5, 4), 1)
                    ],
                    Surfaces = [new("Сетка", new(1, 1, 0.8), 2, 1, false, 0, 0.4)]
                });
                OpenMaterials(window);
                var surfaces = Find<ComboBox>(window, "MaterialSurfaces");
                var assignment = Find<ComboBox>(window, "MaterialAssignment");
                Assert.That(surfaces.Items.Count, Is.EqualTo(8));
                Assert.That(assignment.IsEnabled, Is.False);

                if (selectIn3D)
                {
                    MaterialSurfaceSelectionTests.Viewport(window).SelectedIndex = 1;
                    window.UpdateLayout();
                }

                var view = MaterialSurfaceSelectionTests.ActiveView(window);
                void Assign(string surface, string material, ScenePoint point)
                {
                    if (selectIn3D)
                        MaterialSurfaceSelectionTests.ClickAt(window, view, view.Project(point.X, point.Y, point.Z));
                    else
                        Select(surfaces, surface);

                    Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo(surface));
                    Select(assignment, material);
                    Assert.That(Find<Button>(window, "AssignMaterial").IsEnabled, Is.True);
                    Click(window, "AssignMaterial");
                }

                Assign("Стена 1 · Без материала", "Васильковая краска", new(4, 0, 2.4));
                Assign("Стена 2 · Без материала", "Васильковая краска", new(8, 3, 2.4));
                if (selectIn3D)
                    MaterialSurfaceSelectionTests.OrbitVertically(window, view, -150);
                var ceiling = new ScenePoint(2, 2, scene.Room.Height);
                Assign("Потолок · Без материала", "Белая матовая", ceiling);
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Потолок · Белая матовая"));
                Assign("Потолок · Белая матовая", "Без материала", ceiling);
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Потолок · Без материала"));
                var menu = window.GetVisualDescendants().OfType<Menu>().Single();
                var undo = menu.ItemsSource!.OfType<MenuItem>().Single(item => Equals(item.Header, "Правка"))
                    .ItemsSource!.OfType<MenuItem>().Single();
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Потолок · Белая матовая"));

                Assert.That(surfaces.Items.Cast<object>().Count(item => item.ToString()!.EndsWith(" · Васильковая краска", StringComparison.CurrentCulture)), Is.EqualTo(2));

                var path = Path.Combine(directory.FullName, "materials.lighting.json");
                Assert.That(await window.SaveProjectToPath(path), Is.True);
                await using var stream = File.OpenRead(path);
                var restored = await projectFile.ReadAsync(stream);
                var walls = restored.Materials.Definitions.Single(material => material.Name == "Васильковая краска").Id;
                var ceilingMaterial = restored.Materials.Definitions.Single(material => material.Name == "Белая матовая").Id;
                Assert.That(restored.Materials.AssignedTo(restored.Room!.WallIds[0]), Is.EqualTo(walls));
                Assert.That(restored.Materials.AssignedTo(restored.Room!.WallIds[1]), Is.EqualTo(walls));
                Assert.That(restored.Materials.AssignedTo(PhysicalSurfaces.Ceiling), Is.EqualTo(ceilingMaterial));
                reopened.ShowProject(restored);
                reopened.Show();
                OpenMaterials(reopened);
                var loadedSurfaces = Find<ComboBox>(reopened, "MaterialSurfaces");
                var loadedAssignment = Find<ComboBox>(reopened, "MaterialAssignment");
                Select(loadedSurfaces, "Стена 1 · Васильковая краска");
                Assert.That(loadedAssignment.SelectedItem?.ToString(), Is.EqualTo("Васильковая краска"));
                Select(loadedSurfaces, "Стена 2 · Васильковая краска");
                Assert.That(loadedAssignment.SelectedItem?.ToString(), Is.EqualTo("Васильковая краска"));
                Select(loadedSurfaces, "Потолок · Белая матовая");
                Assert.That(loadedAssignment.SelectedItem?.ToString(), Is.EqualTo("Белая матовая"));
                Assert.That(restored.Materials.Definitions[0].Reflectance, Is.EqualTo(new RgbReflectance(0.1, 0.25, 0.85)));
                return true;
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                    dialog.Close();
                reopened.Hide();
                window.Hide();
                directory.Delete(true);
            }
        }, timeout.Token);
    }
}
