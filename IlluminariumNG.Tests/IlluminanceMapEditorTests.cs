using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

public class IlluminanceMapEditorTests
{
    [Test]
    public async Task LegendMatchesPlanAnd3DColorsAboveSceneGeometry()
    {
        await CheckEditor(async (window, cancellation) =>
        {
            var surface = new CalculationSurface("Рабочая", new(0.5, 0.5, 0.8), 2, 1, false, 0, 1);
            ShowSurface(window, new(new Room(4, 3), [Lamp(1, 1, 1600)])
            {
                Elements = [new BoxObstacle(new(0.58, 0.6), new(1.05, 1.4), 1.5)]
            }, surface);
            await Calculate(window, cancellation);

            var swatches = Find<UniformGrid>(window, "IlluminanceSwatches");
            Assert.That(Find<StackPanel>(window, "IlluminanceLegend").IsEffectivelyVisible, Is.True);
            Assert.That(Find<TextBlock>(window, "IlluminanceScaleMaximum").Text, Is.EqualTo("400"));
            Assert.That(swatches.Children, Has.Count.EqualTo(8));
            var highest = swatches.Children[7];
            var color = MaterialSurfaceSelectionTests.Pixel(window, highest, new(highest.Bounds.Width / 2, 5));
            Assert.That(color, Is.EqualTo(new SKColor(0xF6, 0xDC, 0x82)));

            var plan = MaterialSurfaceSelectionTests.ActiveView(window);
            Assert.That(MaterialSurfaceSelectionTests.Pixel(window, plan, plan.Project(0.76, 1)), Is.EqualTo(color));
            SetView(window, 1);
            var orbit = MaterialSurfaceSelectionTests.ActiveView(window);
            Assert.That(MaterialSurfaceSelectionTests.Pixel(window, orbit, orbit.Project(0.76, 1, 0.8)), Is.EqualTo(color));
            Assert.That(Find<TextBlock>(window, "IlluminanceScaleMaximum").Text, Is.EqualTo("400"));
        });
    }

    [TestCase(0, false, 1)]
    [TestCase(8e-10, false, 8)]
    [TestCase(1600, true, 0)]
    public async Task LegendHandlesZeroSmallAndFullyMaskedMaps(double intensity, bool outside, int swatchCount)
    {
        await CheckEditor(async (window, cancellation) =>
        {
            var surface = new CalculationSurface("Рабочая", new(outside ? 5 : 0.5, 0.5, 0.8), 1, 1, false, 0, 1);
            ShowSurface(window, new(new Room(4, 3), [Lamp(1, 1, intensity)]), surface);
            await Calculate(window, cancellation);

            Assert.That(Find<StackPanel>(window, "IlluminanceLegend").IsEffectivelyVisible, Is.EqualTo(!outside));
            var swatches = Find<UniformGrid>(window, "IlluminanceSwatches");
            Assert.That(swatches.Children, Has.Count.EqualTo(swatchCount));
            if (swatchCount == 1)
            {
                var plan = MaterialSurfaceSelectionTests.ActiveView(window);
                Assert.That(MaterialSurfaceSelectionTests.Pixel(window, plan, plan.Project(0.78, 1)),
                    Is.EqualTo(new SKColor(0x30, 0x3F, 0x79)));
            }
            else if (swatchCount == 8)
            {
                var maximum = Find<TextBlock>(window, "IlluminanceScaleMaximum").Text!;
                Assert.That(double.Parse(maximum, CultureInfo.CurrentCulture), Is.EqualTo(2e-10).Within(1e-15));
            }
        });
    }

    [Test]
    public async Task SelectingOnBothViewsRespectsClippedAndMaskedCells()
    {
        await CheckEditor(async (window, cancellation) =>
        {
            var room = new Room([new(0, 0), new(4, 0), new(4, 1), new(1, 1), new(1, 4), new(0, 4)], 3);
            var surface = new CalculationSurface("Рабочая", new(0.4, 1.5, 0.8), 2, 1, false, 0, 1);
            ShowSurface(window, new(room, [Lamp(0.9f, 2, 1600)]), surface);
            await Calculate(window, cancellation);
            var reading = Find<TextBlock>(window, "IlluminanceReading");
            var plan = MaterialSurfaceSelectionTests.ActiveView(window);
            ClickAt(window, plan, plan.Project(0.8, 2));
            Assert.That(window.IlluminanceMap.SelectedCell?.Column, Is.Zero);
            Assert.That(window.IlluminanceMap.SelectedCell?.Lux, Is.EqualTo(400).Within(1e-6));
            var expectedReading = $"400 лк · X {0.9:G6} м · Y 2 м · Z {0.8:G6} м";
            Assert.That(reading.Text, Is.EqualTo(expectedReading));
            ClickAt(window, plan, plan.Project(1.2, 2));
            Assert.That(window.IlluminanceMap.SelectedCell, Is.Null);
            ClickAt(window, plan, plan.Project(0.8, 2));

            SetView(window, 1);
            Assert.That(reading.Text, Is.EqualTo(expectedReading));
            var orbit = MaterialSurfaceSelectionTests.ActiveView(window);
            ClickAt(window, orbit, orbit.Project(1.2, 2, 0.8));
            Assert.That(window.IlluminanceMap.SelectedCell, Is.Null);
            ClickAt(window, orbit, orbit.Project(0.8, 2, 0.8));
            Assert.That(reading.Text, Is.EqualTo(expectedReading));
            var cellAbove = window.IlluminanceMap.SelectedCell;
            var legend = Find<StackPanel>(window, "IlluminanceLegend");
            SceneViewportTests.ChooseCameraTool(window, "Орбита");
            Drag(window, orbit, new Vector(0, SceneViewportTests.HorizonDrag));
            Assert.That(legend.IsEffectivelyVisible, Is.False);
            Assert.That(reading.Text, Is.EqualTo("Поверните камеру, чтобы увидеть сетку."));
            Assert.That(window.IlluminanceMap.SelectedCell, Is.EqualTo(cellAbove));
            Drag(window, orbit, new Vector(0, -25));
            Assert.That(legend.IsEffectivelyVisible, Is.True);
            Assert.That(reading.Text, Is.EqualTo(expectedReading));
            Assert.That(window.IlluminanceMap.SelectedCell, Is.EqualTo(cellAbove));
            SceneViewportTests.ChooseCameraTool(window, "Выбор");
            ClickAt(window, orbit, orbit.Project(1.9, 2, 0.8));
            Assert.That(window.IlluminanceMap.SelectedCell, Is.Null);
            Assert.That(window.Title, Does.Not.EndWith("*"));
        });
    }

    [Test]
    public async Task VerticalSelectionSurvivesCameraAndViewChanges()
    {
        await CheckEditor(async (window, cancellation) =>
        {
            var edgeAngle = (Math.PI / 2 + 0.63) * 180 / Math.PI;
            var surface = new CalculationSurface("Стена", new(5, 2, 0.2), 2, 2, true, edgeAngle, 1);
            ShowSurface(window, new(new Room(8, 6), [Lamp(6, 4, 1600)]), surface);
            await Calculate(window, cancellation);

            var reading = Find<TextBlock>(window, "IlluminanceReading");
            var legend = Find<StackPanel>(window, "IlluminanceLegend");
            var statistics = Find<TextBlock>(window, "IlluminanceStatistics");
            Assert.That(reading.Text, Is.EqualTo("Вертикальная сетка доступна в 3D."));
            Assert.That(legend.IsEffectivelyVisible, Is.False);
            Assert.That(statistics.IsEffectivelyVisible, Is.True);
            SetView(window, 1);
            Assert.That(legend.IsEffectivelyVisible, Is.False);
            Assert.That(reading.Text, Does.StartWith("Поверните камеру"));
            Assert.That(statistics.IsEffectivelyVisible, Is.True);
            Assert.That(Find<ComboBox>(window, "IlluminanceComponent").IsEnabled, Is.True);

            var orbit = MaterialSurfaceSelectionTests.ActiveView(window);
            SceneViewportTests.ChooseCameraTool(window, "Орбита");
            Drag(window, orbit, 55);
            SceneViewportTests.ChooseCameraTool(window, "Выбор");
            Assert.That(legend.IsEffectivelyVisible, Is.True);
            var sample = window.ResultGrid!.At(1.5, 0.5);
            ClickAt(window, orbit, orbit.Project(sample.X, sample.Y, sample.Z));
            var cell = window.IlluminanceMap.SelectedCell;
            Assert.That(cell, Is.EqualTo(new IlluminanceCell(1, 0, sample, window.Result![1, 0])));
            var selectedReading = reading.Text;

            SceneViewportTests.ChooseCameraTool(window, "Панорама");
            Drag(window, orbit, 20);
            Assert.That(window.IlluminanceMap.SelectedCell, Is.EqualTo(cell));
            SceneViewportTests.ChooseCameraTool(window, "Орбита");
            Drag(window, orbit, -55);
            Assert.That(legend.IsEffectivelyVisible, Is.False);
            Assert.That(reading.Text, Does.StartWith("Поверните камеру"));
            Assert.That(window.IlluminanceMap.SelectedCell, Is.EqualTo(cell));
            SceneViewportTests.ChooseCameraTool(window, "Орбита");
            Drag(window, orbit, 55);
            SceneViewportTests.ChooseCameraTool(window, "Выбор");
            Assert.That(reading.Text, Is.EqualTo(selectedReading));

            SetView(window, 0);
            Assert.That(reading.Text, Is.EqualTo("Вертикальная сетка доступна в 3D."));
            SetView(window, 1);
            Assert.That(reading.Text, Is.EqualTo(selectedReading));
            SetView(window, 0);
            var plan = MaterialSurfaceSelectionTests.ActiveView(window);
            ClickAt(window, plan, plan.Project(sample.X, sample.Y));
            Assert.That(window.IlluminanceMap.SelectedCell, Is.Null);
        });
    }

    [Test]
    public async Task RecalculationAndChangingWorkModeClearTheOldSelection()
    {
        await CheckEditor(async (window, cancellation) =>
        {
            var surface = new CalculationSurface("Рабочая", new(0.5, 0.5, 0.8), 2, 1, false, 0, 1);
            ShowSurface(window, new(new Room(4, 3), [Lamp(1, 1, 1600)]), surface);
            await Calculate(window, cancellation);

            var plan = MaterialSurfaceSelectionTests.ActiveView(window);
            var point = plan.Project(1, 1);
            ClickAt(window, plan, point);
            Assert.That(window.IlluminanceMap.SelectedCell, Is.Not.Null);
            var previous = window.Result;
            var pointer = plan.TranslatePoint(point, window)!.Value;
            window.MouseDown(pointer, MouseButton.Left);
            await Calculate(window, cancellation);
            window.MouseUp(pointer, MouseButton.Left);
            Assert.That(window.Result, Is.EqualTo(previous));
            Assert.That(window.IlluminanceMap.SelectedCell, Is.Null);
            ClickAt(window, plan, plan.Project(1, 1));
            Assert.That(window.IlluminanceMap.SelectedCell, Is.Not.Null);

            Find<ListBox>(window, "WorkMode").SelectedIndex = 0;
            Assert.That(window.IlluminanceMap.SelectedCell, Is.Null);
            Find<ListBox>(window, "WorkMode").SelectedIndex = 2;
            Find<ComboBox>(window, "ReflectionQuality").SelectedIndex = 1;
            Assert.That(window.IlluminanceMap.Maximum, Is.Null);
            Assert.That(Find<StackPanel>(window, "IlluminanceLegend").IsEffectivelyVisible, Is.False);
            Assert.That(window.Title, Does.Not.EndWith("*"));
            var undo = window.GetVisualDescendants().OfType<Menu>().Single().Items.OfType<MenuItem>()
                .Single(item => Equals(item.Header, "Правка")).Items.OfType<MenuItem>().Single();
            Assert.That(undo.IsEnabled, Is.False);
        });
    }

    [Test]
    public async Task SwitchingComponentsUpdatesCellScaleAndStatisticsWithoutCalculatingAgain()
    {
        var factory = new CountingVisibilityFactory();
        await CheckEditor(async (window, cancellation) =>
        {
            var scene = new EditorScene(new Room(4, 3), [Lamp(1, 1, 400) with { Placement = new(2.6, 0, 0, 0) }]);
            scene.TrySetMaterial(null, "Матовый потолок", new(0.6, 0.6, 0.6), out _);
            scene.TryAssignMaterial(PhysicalSurfaces.Ceiling, scene.Materials.Definitions[0].Id, out _);
            ShowSurface(window, scene.SnapshotProject(), new("Стол", new(0.5, 0.5, 0.6), 2, 1, false, 0, 1));
            var selector = Find<ComboBox>(window, "IlluminanceComponent");
            Assert.That(selector.IsEnabled, Is.False);
            await Calculate(window, cancellation);

            var reading = Find<TextBlock>(window, "IlluminanceReading");
            var stats = Find<TextBlock>(window, "IlluminanceStatistics");
            var maximum = Find<TextBlock>(window, "IlluminanceScaleMaximum");
            var original = window.Result!;
            var grid = window.ResultGrid;
            var plan = MaterialSurfaceSelectionTests.ActiveView(window);
            ClickAt(window, plan, plan.Project(2, 1));
            var initial = window.IlluminanceMap.SelectedCell!.Value;
            Assert.That(initial.Lux, Is.EqualTo(original[1, 0]));
            Assert.That(selector.SelectedItem, Is.EqualTo("Суммарный"));

            selector.SelectedIndex = 1;
            var direct = 800 / Math.Pow(5, 1.5);
            var average = (100 + direct) / 2;
            var uniformity = direct / average;
            Assert.Multiple(() =>
            {
                Assert.That(window.IlluminanceMap.SelectedCell?.Lux, Is.EqualTo(direct).Within(1e-9));
                Assert.That(reading.Text, Does.StartWith($"{direct:G6} лк"));
                Assert.That(stats.Text, Is.EqualTo($"Мин. {direct:G6} лк · Средняя {average:G6} лк · Макс. 100 лк · Равномерность {uniformity:G4}"));
                Assert.That(maximum.Text, Is.EqualTo("100"));
                Assert.That(window.GetVisualDescendants().OfType<TextBlock>()
                    .Any(label => label.Text?.StartsWith("Средняя:", StringComparison.Ordinal) == true), Is.False);
            });
            var actualColor = MaterialSurfaceSelectionTests.Pixel(window, plan, plan.Project(2.15, 1));
            Assert.That(actualColor, Is.EqualTo(new SKColor(0x80, 0xBE, 0x78)));

            selector.SelectedIndex = 2;
            var reflected = initial.Lux - direct;
            Assert.That(reflected, Is.GreaterThan(0));
            Assert.That(window.IlluminanceMap.SelectedCell?.Lux, Is.EqualTo(reflected).Within(1e-9));
            Assert.That(window.IlluminanceMap.SelectedCell?.Position, Is.EqualTo(initial.Position));
            Assert.That(window.Result, Is.SameAs(original));
            Assert.That(window.ResultGrid, Is.SameAs(grid));
            Assert.That(factory.Creations, Is.EqualTo(1));
            Assert.That(window.Title, Does.Not.EndWith("*"));
            SetView(window, 1);
            Assert.That(selector.SelectedItem, Is.EqualTo("Отражённый"));
            Assert.That(window.IlluminanceMap.SelectedCell?.Lux, Is.EqualTo(reflected).Within(1e-9));

            await Calculate(window, cancellation);
            Assert.That(selector.SelectedItem, Is.EqualTo("Суммарный"));
            Assert.That(window.IlluminanceMap.SelectedCell, Is.Null);
            Assert.That(factory.Creations, Is.EqualTo(2));
        }, factory);
    }

    private static Luminaire Lamp(float x, float y, double intensity) =>
        new(new(x, y), new([0, 180], [0], [[intensity, intensity]]), new(2.8, 0, 0, 0));

    private static async Task CheckEditor(Func<EditorWindow, CancellationToken, Task> check, IRayVisibilityFactory? factory = null)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var window = new EditorWindow(new JsonProjectFile(), new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()), factory);
            window.Show();
            try
            {
                Find<ListBox>(window, "WorkMode").SelectedIndex = 2;
                window.UpdateLayout();
                await check(window, timeout.Token);
                return true;
            }
            finally
            {
                window.Hide();
            }
        }, timeout.Token);
    }

    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static void ShowSurface(EditorWindow window, LightingProject project, CalculationSurface surface)
    {
        window.ShowProject(project with { Surfaces = [surface] });
        Find<ComboBox>(window, "CalculationSurfaces").SelectedIndex = 1;
    }

    private static async Task Calculate(EditorWindow window, CancellationToken cancellation)
    {
        var previous = window.Result;
        var button = window.GetVisualDescendants().OfType<Button>().Single(control => Equals(control.Content, "Рассчитать"));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        while (window.Result is null || ReferenceEquals(window.Result, previous) || !Equals(button.Content, "Рассчитать"))
            await Task.Delay(5, cancellation);
        window.UpdateLayout();
    }

    private static void SetView(Window window, int index)
    {
        MaterialSurfaceSelectionTests.Viewport(window).SelectedIndex = index;
        window.UpdateLayout();
    }

    private static void ClickAt(Window window, SceneView view, Point point) =>
        MaterialSurfaceSelectionTests.ClickAt(window, view, point);

    private static void Drag(Window window, SceneView view, double distance) =>
        Drag(window, view, new Vector(distance, 0));

    private static void Drag(Window window, SceneView view, Vector delta)
    {
        var start = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), window)!.Value;
        var end = start + delta;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        window.UpdateLayout();
    }

    private sealed class CountingVisibilityFactory : IRayVisibilityFactory
    {
        public int Creations { get; private set; }

        public IRayVisibility Create(Room room, IReadOnlyList<InteriorElement> elements, CancellationToken cancellation = default)
        {
            Creations++;
            return DiffuseReflectionTests.CreateScene(room, elements);
        }
    }
}
