using System.Globalization;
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

public class MaterialCatalogEditorTests
{
    [Test]
    public async Task EmbeddedCatalogUsesCurrentSearchAfterDelayedLoad()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            using var store = new DelayedStore();
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "lights.db"))),
                materialCatalog: new MaterialCatalogViewModel(store));
            try
            {
                OpenMaterials(window);
                await WaitUntil(() => store.Started.IsSet, timeout.Token);
                var search = Find<TextBox>(window, "MaterialSamplesSearch");
                search.Text = "краска";
                search.Text = "бет";
                store.Resume.Set();
                var samples = Find<ListBox>(window, "MaterialSamples");
                await WaitUntil(() => samples.Items.Count == 1, timeout.Token);
                Assert.That(((CatalogMaterial)samples.Items[0]!).Name, Is.EqualTo("Бетон"));
            }
            finally
            {
                store.Resume.Set();
                window.Hide();
                directory.Delete(true);
            }

            return true;
        }, timeout.Token);
    }
    [Test]
    public async Task KeyboardAssignsAndRemovesCatalogMaterial()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var store = new FailingStore { CanLoad = true, CanSave = true };
            store.Add(new("Краска", new(0.2, 0.4, 0.6)));
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "lights.db"))),
                materialCatalog: new MaterialCatalogViewModel(store));
            static void Press(Window owner, Key key, PhysicalKey physical)
            {
                owner.KeyPress(key, RawInputModifiers.None, physical, null);
                if (owner.IsVisible)
                {
                    owner.KeyRelease(key, RawInputModifiers.None, physical, null);
                    owner.UpdateLayout();
                }
            }

            try
            {
                OpenMaterials(window);
                var surfaces = Find<ComboBox>(window, "MaterialSurfaces");
                Assert.That(surfaces.Focus(), Is.True);
                Press(window, Key.Down, PhysicalKey.ArrowDown);
                Assert.That(surfaces.SelectedItem, Is.Not.Null);
                var pick = Find<Button>(window, "OpenMaterialCatalog");
                Assert.That(pick.Focus(), Is.True);
                Assert.That(pick.IsKeyboardFocusWithin, Is.True);
                Press(window, Key.Enter, PhysicalKey.Enter);
                await WaitUntil(() => window.OwnedWindows.OfType<MaterialCatalogWindow>().Any(), timeout.Token);
                var dialog = window.OwnedWindows.OfType<MaterialCatalogWindow>().Single();
                await WaitUntil(() => dialog.IsVisible, timeout.Token);
                dialog.UpdateLayout();
                var entries = Find<ListBox>(dialog, "MaterialCatalogEntries");
                Assert.That(entries.Focus(), Is.True);
                Press(dialog, Key.Down, PhysicalKey.ArrowDown);
                Assert.That(entries.SelectedItem, Is.Not.Null);
                var choose = Find<Button>(dialog, "ImportCatalogMaterial");
                Assert.That(choose.Focus(), Is.True);
                Press(dialog, Key.Enter, PhysicalKey.Enter);
                await WaitUntil(() => ((Control)window.Content!).IsEnabled, timeout.Token);
                var assign = Find<Button>(window, "AssignMaterial");
                Assert.That(assign.Focus(), Is.True);
                Press(window, Key.Enter, PhysicalKey.Enter);
                Assert.That(surfaces.SelectedItem!.ToString(), Does.Contain("Краска"));
                var assignments = Find<ComboBox>(window, "MaterialAssignment");
                Assert.That(assignments.Focus(), Is.True);
                Press(window, Key.Up, PhysicalKey.ArrowUp);
                Assert.That(assignments.SelectedItem!.ToString(), Is.EqualTo("Без материала"));
                Assert.That(assign.Focus(), Is.True);
                Press(window, Key.Enter, PhysicalKey.Enter);
                Assert.That(surfaces.SelectedItem!.ToString(), Does.Contain("Без материала"));
                var command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
                window.KeyPress(Key.Z, command, PhysicalKey.Z, null);
                window.KeyRelease(Key.Z, command, PhysicalKey.Z, null);
                Assert.That(surfaces.SelectedItem!.ToString(), Does.Contain("Краска"));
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
    [Test]
    public async Task EmbeddedCatalogReportsFailureAndReloadsOnReentry()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var store = new FailingStore { CanSave = true };
            store.Add(new("Краска", default));
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "lights.db"))),
                materialCatalog: new MaterialCatalogViewModel(store));
            try
            {
                OpenMaterials(window);
                await WaitUntil(() => Find<TextBlock>(window, "MaterialCatalogError").Text == "Ошибка чтения каталога.", timeout.Token);
                Find<ComboBox>(window, "MaterialSurfaces").SelectedIndex = 0;
                Assert.That(Find<ComboBox>(window, "MaterialAssignment").IsEnabled, Is.True);
                store.CanLoad = true;
                var modes = Find<ListBox>(window, "WorkMode");
                modes.SelectedItem = modes.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Geometry));
                modes.SelectedItem = modes.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, EditorWorkMode.Materials));
                await WaitUntil(() => Find<ListBox>(window, "MaterialSamples").Items.Count == 1, timeout.Token);
                Assert.That(Find<TextBlock>(window, "MaterialCatalogError").Text, Is.Empty);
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
    [Test]
    public async Task EmbeddedCatalogFiltersWithoutSurfaceAndReloadsAfterManager()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var store = new FailingStore { CanLoad = true, CanSave = true };
            var first = new CatalogMaterial("Краска", new(0.1, 0.2, 0.3));
            var second = new CatalogMaterial("Краска", new(0.4, 0.5, 0.6));
            store.Add(first);
            store.Add(second);
            store.Add(new("Бетон", default));
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "lights.db"))),
                materialCatalog: new MaterialCatalogViewModel(store));
            try
            {
                OpenMaterials(window);
                var samples = Find<ListBox>(window, "MaterialSamples");
                await WaitUntil(() => samples.Items.Count == 3, timeout.Token);
                var search = Find<TextBox>(window, "MaterialSamplesSearch");
                search.Text = "РАС";
                await WaitUntil(() => samples.Items.Count == 2, timeout.Token);
                Assert.That(samples.Items.Cast<CatalogMaterial>(), Is.EquivalentTo(new[] { first, second }));
                window.UpdateLayout();
                var text = samples.GetVisualDescendants().OfType<TextBlock>().Select(item => item.Text).ToArray();
                Assert.That(text, Does.Contain(first.Name));
                Assert.That(text, Does.Contain(MaterialCatalogWindow.FormatRgb(first.Reflectance)));
                Assert.That(text, Does.Contain(MaterialCatalogWindow.FormatRgb(second.Reflectance)));
                search.Text = "";
                await WaitUntil(() => samples.Items.Count == 3, timeout.Token);
                search.Text = "новая";
                OpenCatalogManager(window);
                await WaitUntil(() => window.OwnedWindows.OfType<MaterialCatalogWindow>().Any(), timeout.Token);
                var manager = window.OwnedWindows.OfType<MaterialCatalogWindow>().Single();
                Click(manager, "CreateCatalogMaterial");
                var form = manager.OwnedWindows.Single();
                FillMaterial(form, new("Новая краска", new(0.7, 0.8, 0.9)));
                Click(form, "SaveMaterial");
                await WaitUntil(() => !form.IsVisible, timeout.Token);
                manager.Close();
                await WaitUntil(() => samples.Items.Count == 1, timeout.Token);
                Assert.That(((CatalogMaterial)samples.Items[0]!).Name, Is.EqualTo("Новая краска"));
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
                var orbit = MaterialSurfaceSelectionTests.ActiveView(target);
                MaterialSurfaceSelectionTests.OrbitVertically(target, orbit, -150);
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

    private sealed class DelayedStore : IMaterialCatalogStore, IDisposable
    {
        public ManualResetEventSlim Started { get; } = new();
        public ManualResetEventSlim Resume { get; } = new();
        public IReadOnlyList<CatalogMaterial> Load()
        {
            Started.Set();
            if (!Resume.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException();
            return [new("Краска", default), new("Бетон", default)];
        }

        public bool Add(CatalogMaterial material) => false;
        public void Dispose()
        {
            Started.Dispose();
            Resume.Dispose();
        }
    }
}
