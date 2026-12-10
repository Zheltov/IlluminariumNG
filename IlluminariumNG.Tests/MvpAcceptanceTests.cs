using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Embree;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class MvpAcceptanceTests
{
    private const double LuxTolerance = 1e-8;
    private static readonly RoomPoint[] Outline = [new(1, 1), new(7, 1), new(7, 3), new(4, 3), new(4, 5), new(1, 5)];

    private sealed record Variant(double[,] Total, double[,] Direct, double[,] Reflected, IlluminanceStatistics Statistics);

    [Test]
    public async Task BuildsSavesReopensAndComparesLightingVariants()
    {
        DiffuseReflectionTests.CreateScene(new Room(2, 2), []).Dispose();
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var catalogPath = Path.Combine(directory.FullName, "catalog.db");
            var iesPath = Path.Combine(directory.FullName, "reference.ies");
            var projectPath = Path.Combine(directory.FullName, "reference.lighting.json");
            var projectFile = new JsonProjectFile();
            var factory = new EmbreeVisibilityFactory();
            var window = new EditorWindow(projectFile, new(new SqliteLuminaireCatalog(catalogPath)), factory);
            var reopened = new EditorWindow(projectFile, new(new LuminaireManipulatorTests.EmptyCatalog()), factory);
            try
            {
                await File.WriteAllTextAsync(iesPath, """
                    IESNA:LM-63-2002
                    [LUMCAT] Контрольный светильник
                    TILT=NONE
                    1 1000 1 2 1 1 2 0 0 0 1 1 10
                    0 180
                    0
                    400 400
                    """, timeout.Token);
                var matte = new SurfaceMaterial(Guid.NewGuid(), "Матовый", new(0.6, 0.6, 0.6));
                window.ShowProject(new(new Room(8, 6), []) { Materials = new([matte], []) });
                window.Show();
                window.UpdateLayout();

                await BuildRoom(window, timeout.Token);
                SetMode(window, 1);
                await PlaceLight(window, new(2, 2), iesPath, timeout.Token);
                await PlaceLight(window, new(5.5, 2), null, timeout.Token);
                Assert.That(window.Lights, Has.Count.EqualTo(2));
                Assert.That(window.Lights.All(light => light.Distribution.Intensity(30, 0) == 400), Is.True);
                AssignMaterial(window);
                AddGrid(window);

                var original = await CalculateVariant(window, timeout.Token);
                Assert.That(await window.SaveProjectToPath(projectPath), Is.True);
                File.Delete(iesPath);
                File.Delete(catalogPath);
                Assert.That(File.Exists(iesPath) || File.Exists(catalogPath), Is.False);
                LightingProject restored;
                await using (var saved = File.OpenRead(projectPath))
                    restored = await projectFile.ReadAsync(saved);

                Assert.That(restored.Room.Vertices, Is.EqualTo(Outline));
                Assert.That(restored.Elements.OfType<Partition>().Single().Openings, Has.Length.EqualTo(1));
                Guid[] materialSurfaces = [PhysicalSurfaces.Floor, PhysicalSurfaces.Ceiling];
                Assert.That(restored.Materials.Assignments.Keys, Is.EquivalentTo(materialSurfaces));
                Assert.That(restored.Surfaces.Single().Name, Is.EqualTo("Контрольная сетка"));
                Assert.That(restored.Lights, Has.Length.EqualTo(2));
                Assert.That(restored.Lights.All(light => light.Distribution.Intensity(30, 0) == 400), Is.True);
                reopened.ShowProject(restored);
                reopened.Show();
                SetMode(reopened, 2);
                Find<ComboBox>(reopened, "CalculationSurfaces").SelectedIndex = 1;
                var afterOpening = await CalculateVariant(reopened, timeout.Token);
                CheckReopenedMap(original.Total, afterOpening.Total);
                CheckReopenedMap(original.Direct, afterOpening.Direct);
                CheckReopenedMap(original.Reflected, afterOpening.Reflected);
                Assert.That(afterOpening.Statistics.Average, Is.EqualTo(original.Statistics.Average).Within(LuxTolerance));

                MoveFirstLight(reopened);
                Assert.That(reopened.Lights[1], Is.SameAs(restored.Lights[1]));
                Assert.That(reopened.Lights[0].Position.X, Is.EqualTo(3));
                Assert.That(reopened.Lights[0].Position.Y, Is.EqualTo(2));
                Assert.That(reopened.Lights[0].Placement, Is.EqualTo(restored.Lights[0].Placement));
                var alternative = await CalculateVariant(reopened, timeout.Token);
                var expectedDrop = 100 - 800 / Math.Pow(5, 1.5);
                Assert.That(afterOpening.Direct[0, 0] - alternative.Direct[0, 0], Is.EqualTo(expectedDrop).Within(LuxTolerance));
                Assert.That(alternative.Statistics.Average, Is.Not.EqualTo(afterOpening.Statistics.Average).Within(LuxTolerance));
                WriteVariant("Исходный", original);
                WriteVariant("После перемещения", alternative);
                return true;
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                    dialog.Close();
                window.Hide();
                reopened.Hide();
                directory.Delete(true);
            }
        }, timeout.Token);
    }

    private static async Task BuildRoom(EditorWindow window, CancellationToken cancellation)
    {
        ClickButton(window, "Новый контур");
        foreach (var point in Outline)
            ClickPlan(window, point);
        ClickButton(window, "Замкнуть");
        Assert.That(window.Room.Vertices, Is.EqualTo(Outline));

        ClickButton(window, "Перегородка");
        ClickPlan(window, new(4, 1.5));
        ClickPlan(window, new(4, 2.75));
        await ApplyDialog(window, cancellation);
        ClickButton(window, "Проём");
        ClickPlan(window, new(4, 1.75));
        await ApplyDialog(window, cancellation);
        var partition = window.InteriorElements.OfType<Partition>().Single();
        Assert.That(partition.Openings, Has.Length.EqualTo(1));
    }

    private static async Task ApplyDialog(Window owner, CancellationToken cancellation)
    {
        await WaitUntil(() => owner.OwnedWindows.Count > 0, cancellation);
        ClickButton(owner.OwnedWindows.Single(), "Применить");
        await WaitUntil(() => owner.OwnedWindows.Count == 0, cancellation);
        owner.UpdateLayout();
    }

    private static async Task PlaceLight(EditorWindow window, RoomPoint point, string? iesPath, CancellationToken cancellation)
    {
        ClickButton(window, "Добавить…");
        await WaitUntil(() => window.OwnedWindows.OfType<LuminaireCatalogWindow>().Any(), cancellation);
        var catalog = window.OwnedWindows.OfType<LuminaireCatalogWindow>().Single();
        if (iesPath is not null)
        {
            await using var ies = File.OpenRead(iesPath);
            await catalog.ImportPhotometry(ies, Path.GetFileName(iesPath));
        }

        var models = catalog.GetVisualDescendants().OfType<ListBox>().Single();
        Assert.That(models.Items, Has.Count.EqualTo(1));
        models.SelectedIndex = 0;
        ClickButton(catalog, "Разместить на плане");
        await WaitUntil(() => ((Grid)window.Content!).IsEnabled, cancellation);
        window.UpdateLayout();
        ClickPlan(window, point);
    }

    private static void AssignMaterial(EditorWindow window)
    {
        SetMode(window, 3);
        var surfaces = Find<ComboBox>(window, "MaterialSurfaces");
        var materials = Find<ComboBox>(window, "MaterialAssignment");
        foreach (var name in new[] { "Пол", "Потолок" })
        {
            surfaces.SelectedItem = surfaces.Items.Single(item => item!.ToString() == $"{name} · Без материала");
            materials.SelectedItem = materials.Items.Single(item => item!.ToString() == "Матовый");
            Find<Button>(window, "AssignMaterial").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }

    private static void AddGrid(EditorWindow window)
    {
        SetMode(window, 2);
        Find<TextBox>(window, "SurfaceName").Text = "Контрольная сетка";
        (string Name, double Value)[] fields =
        [
            ("SurfaceX", 1.5), ("SurfaceY", 1.5), ("SurfaceZ", 0.8),
            ("SurfaceWidth", 5), ("SurfaceLength", 3), ("SurfaceStep", 1)
        ];
        foreach (var (name, value) in fields)
        {
            Find<TextBox>(window, name).Text = value.ToString(CultureInfo.CurrentCulture);
        }

        Find<Button>(window, "AddSurface").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That(Find<ComboBox>(window, "CalculationSurfaces").SelectedItem, Is.EqualTo("Контрольная сетка"));
    }

    private static async Task<Variant> CalculateVariant(EditorWindow window, CancellationToken cancellation)
    {
        var viewport = MaterialSurfaceSelectionTests.Viewport(window);
        viewport.SelectedIndex = 0;
        ClickButton(window, "Рассчитать");
        await WaitUntil(() => window.Result is not null, cancellation);
        window.UpdateLayout();
        Assert.That(window.ResultGrid!.Columns, Is.EqualTo(5));
        Assert.That(window.ResultGrid.Rows, Is.EqualTo(3));

        var map = window.IlluminanceMap;
        var total = map.Values!;
        var stats = map.Statistics!.Value;
        ClickPlan(window, new(2, 2));
        var sample = map.SelectedCell!.Value;
        Assert.That(sample.Position, Is.EqualTo(new ScenePoint(2, 2, 0.8)));
        viewport.SelectedIndex = 1;
        window.UpdateLayout();
        Assert.That(map.SelectedCell, Is.EqualTo(sample));
        var view = MaterialSurfaceSelectionTests.ActiveView(window);
        MaterialSurfaceSelectionTests.ClickAt(window, view, view.Project(sample.Position.X, sample.Position.Y, sample.Position.Z));
        Assert.That(map.SelectedCell, Is.EqualTo(sample));
        Assert.That(Find<TextBlock>(window, "IlluminanceStatistics").Text, Does.Contain($"Средняя {stats.Average:G6} лк"));

        var selector = Find<ComboBox>(window, "IlluminanceComponent");
        selector.SelectedIndex = 1;
        var direct = map.Values!;
        Assert.That(map.SelectedCell?.Lux, Is.EqualTo(direct[0, 0]));
        selector.SelectedIndex = 2;
        var reflected = map.Values!;
        Assert.That(map.SelectedCell?.Lux, Is.EqualTo(reflected[0, 0]));
        Assert.That(reflected[0, 0], Is.Positive);
        Assert.That(sample.Lux, Is.EqualTo(direct[0, 0] + reflected[0, 0]).Within(LuxTolerance));
        Assert.That(total[4, 2], Is.NaN);
        selector.SelectedIndex = 0;
        return new(total, direct, reflected, stats);
    }

    private static void MoveFirstLight(EditorWindow window)
    {
        SetMode(window, 1);
        MaterialSurfaceSelectionTests.Viewport(window).SelectedIndex = 0;
        window.Select(0);
        window.UpdateLayout();
        var plan = MaterialSurfaceSelectionTests.ActiveView(window);
        var start = plan.TranslatePoint(plan.Marker(window.Lights[0]), window)!.Value;
        var end = plan.TranslatePoint(plan.Project(3, 2), window)!.Value;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        SetMode(window, 2);
    }

    private static void CheckReopenedMap(double[,] original, double[,] restored)
    {
        Assert.That(restored.GetLength(0), Is.EqualTo(original.GetLength(0)));
        Assert.That(restored.GetLength(1), Is.EqualTo(original.GetLength(1)));
        for (var x = 0; x < original.GetLength(0); x++)
        {
            for (var y = 0; y < original.GetLength(1); y++)
            {
                if (double.IsNaN(original[x, y]))
                    Assert.That(restored[x, y], Is.NaN);
                else
                    Assert.That(restored[x, y], Is.EqualTo(original[x, y]).Within(LuxTolerance));
            }
        }
    }

    private static void WriteVariant(string name, Variant variant) => TestContext.Out.WriteLine(
        $"{name}: прямой {variant.Direct[0, 0]:F6}, отражённый {variant.Reflected[0, 0]:F6}, сумма {variant.Total[0, 0]:F6}, " +
        $"мин. {variant.Statistics.Minimum:F6}, средняя {variant.Statistics.Average:F6}, макс. {variant.Statistics.Maximum:F6} лк, " +
        $"равномерность {variant.Statistics.Uniformity:F6}.");

    private static void SetMode(Window window, int index)
    {
        Find<TabControl>(window, "WorkMode").SelectedIndex = index;
        window.UpdateLayout();
    }

    private static void ClickPlan(Window window, RoomPoint point)
    {
        var plan = MaterialSurfaceSelectionTests.ActiveView(window);
        MaterialSurfaceSelectionTests.ClickAt(window, plan, plan.Project(point.X, point.Y));
    }

    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static void ClickButton(Window window, string label) => window.GetVisualDescendants().OfType<Button>()
        .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task WaitUntil(Func<bool> condition, CancellationToken cancellation)
    {
        while (!condition())
            await Task.Delay(5, cancellation);
    }
}
