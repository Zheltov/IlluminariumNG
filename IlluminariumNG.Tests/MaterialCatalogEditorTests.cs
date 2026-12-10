using System.Globalization;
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

public class MaterialCatalogEditorTests
{
    [Test]
    public async Task CreatesInSeparateCatalogAndAssignsInAnotherProject()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var file = new JsonProjectFile();
            var luminaires = new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "lights.db")));
            var path = Path.Combine(directory.FullName, "materials.db");
            EditorWindow NewEditor()
            {
                return new(file, luminaires,
                materialCatalog: new MaterialCatalogViewModel(new SqliteMaterialCatalog(path)));
            }

            var source = NewEditor();
            var target = NewEditor();
            var reopened = new EditorWindow(file, luminaires);
            try
            {
                var original = new CatalogMaterial("Синяя краска", new(0.1, 0.25, 0.8));
                source.Show();
                var sourceMode = Find<ListBox>(source, "WorkMode");
                var initialTab = sourceMode.SelectedItem;
                OpenCatalogManager(source);
                await WaitUntil(() => source.OwnedWindows.OfType<MaterialCatalogWindow>().Any(), timeout.Token);
                var manager = source.OwnedWindows.OfType<MaterialCatalogWindow>().Single();
                Assert.That(HasButton(manager, "ImportCatalogMaterial"), Is.False);
                Click(manager, "CreateCatalogMaterial");
                var form = manager.OwnedWindows.Single();
                Click(form, "SaveMaterial");
                Assert.That(Find<TextBlock>(form, "MaterialError").Text, Does.Contain("название"));
                FillMaterial(form, original with { Reflectance = new(0.1, -0.25, 0.8) });
                Click(form, "SaveMaterial");
                Assert.That(Find<TextBlock>(form, "MaterialError").Text, Does.Contain("от 0 до 1"));
                Assert.That(Find<ListBox>(manager, "MaterialCatalogEntries").Items, Is.Empty);
                FillMaterial(form, original);
                Click(form, "SaveMaterial");
                var managedEntries = Find<ListBox>(manager, "MaterialCatalogEntries");
                await WaitUntil(() => managedEntries.Items.Count == 1, timeout.Token);
                Assert.That(managedEntries.SelectedItem, Is.EqualTo(original));
                manager.Close();
                await WaitUntil(() => ((Control)source.Content!).IsEnabled, timeout.Token);
                Assert.That(new SqliteMaterialCatalog(path).Load().Single(), Is.EqualTo(original));
                Assert.That(sourceMode.SelectedItem, Is.SameAs(initialTab));
                Assert.That(source.Title, Does.Not.EndWith("*"));
                Assert.That(Undo(source).IsEnabled, Is.False);

                var other = new EditorScene(new Room(8, 6), []);
                Assert.That(other.TrySetMaterial(null, original.Name, new(0.4, 0.5, 0.6), out _), Is.True);
                target.ShowProject(other.SnapshotProject());
                OpenMaterials(target);
                Assert.That(HasButton(target, "AddMaterial"), Is.False);
                Assert.That(HasButton(target, "EditMaterial"), Is.False);
                Assert.That(HasButton(target, "SaveToMaterialCatalog"), Is.False);
                Assert.That(Find<Button>(target, "OpenMaterialCatalog").IsEnabled, Is.False);

                MaterialSurfaceSelectionTests.Viewport(target).SelectedIndex = 1;
                target.UpdateLayout();
                Find<CheckBox>(target, "ShowMaterialCeiling").IsChecked = true;
                var orbit = MaterialSurfaceSelectionTests.ActiveView(target);
                MaterialSurfaceSelectionTests.ClickAt(target, orbit, orbit.Project(2, 2, target.Room.Height));
                var surfaces = Find<ComboBox>(target, "MaterialSurfaces");
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Потолок · Без материала"));
                var assignments = Find<ComboBox>(target, "MaterialAssignment");
                async Task<MaterialCatalogWindow> Picker()
                {
                    Click(target, "OpenMaterialCatalog");
                    await WaitUntil(() => target.OwnedWindows.OfType<MaterialCatalogWindow>().Any(), timeout.Token);
                    var catalog = target.OwnedWindows.OfType<MaterialCatalogWindow>().Single();
                    Assert.That(HasButton(catalog, "CreateCatalogMaterial"), Is.False);
                    return catalog;
                }

                var cancelled = await Picker();
                cancelled.Close();
                await WaitUntil(() => ((Control)target.Content!).IsEnabled, timeout.Token);
                Assert.That(target.Title, Does.Not.EndWith("*"));
                Assert.That(Undo(target).IsEnabled, Is.False);
                Assert.That(assignments.Items.Count, Is.EqualTo(2));

                async Task Pick()
                {
                    var catalog = await Picker();
                    Find<TextBox>(catalog, "MaterialCatalogSearch").Text = "сИНЯЯ";
                    var entries = Find<ListBox>(catalog, "MaterialCatalogEntries");
                    await WaitUntil(() => entries.Items.Count == 1, timeout.Token);
                    entries.SelectedIndex = 0;
                    Click(catalog, "ImportCatalogMaterial");
                    await WaitUntil(() => ((Control)target.Content!).IsEnabled, timeout.Token);
                }

                await Pick();
                var importedLabel = $"{original.Name} · {MaterialCatalogWindow.FormatRgb(original.Reflectance)}";
                Assert.That(assignments.Items.Count, Is.EqualTo(3));
                Assert.That(assignments.SelectedItem?.ToString(), Is.EqualTo(importedLabel));
                Assert.That(Find<Button>(target, "AssignMaterial").IsEnabled, Is.True);
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo("Потолок · Без материала"));

                assignments.SelectedIndex = 0;
                await Pick();
                Assert.That(assignments.Items.Count, Is.EqualTo(3));
                Assert.That(assignments.SelectedItem?.ToString(), Is.EqualTo(importedLabel));
                Click(target, "AssignMaterial");
                Assert.That(surfaces.SelectedItem?.ToString(), Is.EqualTo($"Потолок · {importedLabel}"));

                var projectPath = Path.Combine(directory.FullName, "target.lighting.json");
                Assert.That(await target.SaveProjectToPath(projectPath), Is.True);
                File.Delete(path);
                await using var stream = File.OpenRead(projectPath);
                var project = await file.ReadAsync(stream);
                reopened.ShowProject(project);
                OpenMaterials(reopened);
                var imported = project.Materials.Definitions.Single(entry => entry.Reflectance == original.Reflectance);
                Assert.That(imported.Name, Is.EqualTo(original.Name));
                Assert.That(project.Materials.AssignedTo(PhysicalSurfaces.Ceiling), Is.EqualTo(imported.Id));
                Assert.That(Find<ComboBox>(reopened, "MaterialSurfaces").Items.Any(item =>
                    item!.ToString() == $"Потолок · {importedLabel}"), Is.True);
            }
            finally
            {
                CloseDialogs(source);
                CloseDialogs(target);
                source.Hide();
                target.Hide();
                reopened.Hide();
                directory.Delete(true);
            }

            return true;
        }, timeout.Token);
    }

    [Test]
    public async Task ReportsCatalogReadAndWriteErrorsAndCanRetry()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var store = new FailingStore();
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "lights.db"))),
                materialCatalog: new MaterialCatalogViewModel(store));
            try
            {
                window.Show();
                OpenCatalogManager(window);
                await WaitUntil(() => window.OwnedWindows.Any(), timeout.Token);
                var error = window.OwnedWindows.Single();
                Assert.That(error.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Ошибка чтения каталога."), Is.True);
                error.Close();
                await WaitUntil(() => ((Control)window.Content!).IsEnabled, timeout.Token);

                store.CanLoad = true;
                OpenCatalogManager(window);
                await WaitUntil(() => window.OwnedWindows.OfType<MaterialCatalogWindow>().Any(), timeout.Token);
                var catalog = window.OwnedWindows.Single();
                Click(catalog, "CreateCatalogMaterial");
                var form = catalog.OwnedWindows.Single();
                FillMaterial(form, new("Штукатурка", new(0.7, 0.8, 0.9)));
                Click(form, "SaveMaterial");
                await WaitUntil(() => Find<TextBlock>(form, "MaterialError").Text == "Ошибка записи каталога.", timeout.Token);
                Assert.That(form.IsVisible, Is.True);

                store.CanSave = true;
                Click(form, "SaveMaterial");
                var entries = Find<ListBox>(catalog, "MaterialCatalogEntries");
                await WaitUntil(() => entries.Items.Count == 1, timeout.Token);
                catalog.Close();
                await WaitUntil(() => ((Control)window.Content!).IsEnabled, timeout.Token);
                Assert.That(window.Title, Does.Not.EndWith("*"));
                Assert.That(Undo(window).IsEnabled, Is.False);
            }
            finally
            {
                CloseDialogs(window);
                window.Hide();
                directory.Delete(true);
            }

            return true;
        }, timeout.Token);
    }

    private static void OpenCatalogManager(EditorWindow window) =>
        window.GetVisualDescendants().OfType<Menu>().Single().Items.OfType<MenuItem>()
            .Single(item => item.Name == "ManageMaterialCatalog").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static MenuItem Undo(EditorWindow window) =>
        window.GetVisualDescendants().OfType<Menu>().Single().Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, "Правка")).Items.OfType<MenuItem>().Single();

    private static bool HasButton(Window window, string name) =>
        window.GetVisualDescendants().OfType<Button>().Any(button => button.Name == name);

    private static void FillMaterial(Window form, CatalogMaterial material)
    {
        Find<TextBox>(form, "MaterialName").Text = material.Name;
        Find<TextBox>(form, "MaterialR").Text = material.Reflectance.R.ToString(CultureInfo.CurrentCulture);
        Find<TextBox>(form, "MaterialG").Text = material.Reflectance.G.ToString(CultureInfo.CurrentCulture);
        Find<TextBox>(form, "MaterialB").Text = material.Reflectance.B.ToString(CultureInfo.CurrentCulture);
    }

    private static void CloseDialogs(Window owner)
    {
        foreach (var dialog in owner.OwnedWindows.ToArray())
        {
            CloseDialogs(dialog);
            dialog.Close();
        }
    }

    private static void OpenMaterials(EditorWindow window)
    {
        window.Show();
        var mode = Find<ListBox>(window, "WorkMode");
        mode.SelectedItem = mode.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Materials));
        window.UpdateLayout();
    }

    private static T Find<T>(Window owner, string name) where T : Control =>
        owner.GetVisualDescendants().OfType<T>().Single(view => view.Name == name);

    private static void Click(Window owner, string name) =>
        Find<Button>(owner, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task WaitUntil(Func<bool> ready, CancellationToken cancellation)
    {
        while (!ready())
            await Task.Delay(5, cancellation);
    }

    private sealed class FailingStore : IMaterialCatalogStore
    {
        private readonly List<CatalogMaterial> _materials = [];
        public bool CanLoad { get; set; }
        public bool CanSave { get; set; }

        public IReadOnlyList<CatalogMaterial> Load() =>
            CanLoad ? _materials.ToArray() : throw new IOException("Ошибка чтения каталога.");

        public bool Add(CatalogMaterial material)
        {
            if (!CanSave)
                throw new IOException("Ошибка записи каталога.");
            _materials.Add(material);
            return true;
        }
    }
}
