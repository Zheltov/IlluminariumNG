using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class ReflectionEditorTests
{
    private static readonly Photometry Constant = new([0, 180], [0], [[400, 400]]);

    [Test]
    public async Task ImportAndAssignDiscardsInFlightCalculation()
    {
        using var factory = new SceneFactory();
        var editor = new EditorScene(new Room(4, 4), [new Luminaire(new(2, 2), Constant, new(2, 0, 0, 0))], factory);
        Assert.That(editor.TryImportAndAssignMaterial(PhysicalSurfaces.Ceiling, new("Белый", new(0.6, 0.6, 0.6)), out _), Is.True);
        editor.TrySetSurface(null, new("Стол", new(1.5, 1.5, 1), 1, 1, false, 0, 1), out _);
        await editor.CalculateAsync(default);
        var previous = editor.CalculationResult;
        Assert.That(previous, Is.Not.Null);
        var state = editor.StateId;
        var materials = editor.Materials;
        Assert.That(editor.TryImportAndAssignMaterial(Guid.NewGuid(), new("Белый", new(0.6, 0.6, 0.6)), out _), Is.False);
        Assert.That(editor.TryImportAndAssignMaterial(PhysicalSurfaces.Ceiling, new("", default), out _), Is.False);
        Assert.That(editor.TryImportAndAssignMaterial(PhysicalSurfaces.Ceiling, new("Белый", new(0.6, 0.6, 0.6)), out _), Is.True);
        Assert.That(editor.StateId, Is.EqualTo(state));
        Assert.That(editor.Materials, Is.SameAs(materials));
        Assert.That(editor.CalculationResult, Is.SameAs(previous));
        factory.Pause = true;
        var pending = editor.CalculateAsync(default);
        try
        {
            await factory.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(editor.TryImportAndAssignMaterial(PhysicalSurfaces.Ceiling, new("Чёрный", default), out _), Is.True);
            Assert.That(editor.CalculationResult, Is.Null);
        }
        finally
        {
            factory.Resume.Set();
        }

        Assert.That(await pending, Is.Null);
        Assert.That(editor.CalculationResult, Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task EditorPublishesContributionsAndMasksExteriorCells(bool vertical)
    {
        var surface = vertical
            ? new CalculationSurface("Стена", new(0, 2.5, 0.3), 8, 1, true, 0, 4)
            : new CalculationSurface("Стол", new(0, 1, 0.8), 8, 1, false, 0, 4);
        var light = new Luminaire(vertical ? new(2, 0.5f) : new(2, 1.5f), Constant, new(vertical ? 0.8 : 2.8, 0, 0, 0));
        using var factory = new SceneFactory();
        var room = new Room([new(0, 0), new(4, 0), new(4, 4), new(0, 4)], 3.2);
        var editor = new EditorScene(room, [light], factory);
        editor.TrySetMaterial(null, "Белый", new(0.6, 0.6, 0.6), out _);
        editor.TryAssignMaterial(PhysicalSurfaces.Ceiling, editor.Materials.Definitions[0].Id, out _);
        Assert.That(editor.TrySetSurface(null, surface, out _), Is.True);

        var total = await editor.CalculateAsync(default);
        var result = editor.CalculationResult!;
        Assert.Multiple(() =>
        {
            Assert.That(result.Total, Is.SameAs(total));
            Assert.That(result.Total, Is.SameAs(editor.Result));
            Assert.That(result.Direct[0, 0], Is.EqualTo(100).Within(1e-6));
            Assert.That(result.Reflected[0, 0], Is.GreaterThan(0));
            Assert.That(result.Total[0, 0], Is.EqualTo(result.Direct[0, 0] + result.Reflected[0, 0]));
            Assert.That(result.Direct[1, 0], Is.NaN);
            Assert.That(result.Reflected[1, 0], Is.NaN);
            Assert.That(result.Total[1, 0], Is.NaN);
        });

        var other = new CalculationSurface("Другая сетка", new(0, 0, 2), 4, 4, false, 0, 2);
        Assert.That(editor.TrySetSurface(null, other, out _), Is.True);
        editor.SelectSurface(0);
        var repeated = await editor.CalculateAsync(default);
        Assert.That(repeated![0, 0], Is.EqualTo(result.Total[0, 0]).Within(1e-9));
    }

    [Test]
    public async Task ChangingMaterialDiscardsAllInFlightContributions()
    {
        using var factory = new SceneFactory();
        var room = new Room(4, 4);
        var editor = new EditorScene(room, [new Luminaire(new(2, 2), Constant, new(2, 0, 0, 0))], factory);
        editor.TrySetMaterial(null, "Белый", new(0.6, 0.6, 0.6), out _);
        editor.TrySetMaterial(null, "Чёрный", default, out _);
        editor.TryAssignMaterial(PhysicalSurfaces.Ceiling, editor.Materials.Definitions[0].Id, out _);
        editor.TrySetSurface(null, new("Стол", new(1.5, 1.5, 1), 1, 1, false, 0, 1), out _);

        await editor.CalculateAsync(default);
        Assert.That(editor.CalculationResult!.Reflected[0, 0], Is.GreaterThan(0));
        factory.Pause = true;
        var pending = editor.CalculateAsync(default);
        try
        {
            await factory.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(editor.TryAssignMaterial(PhysicalSurfaces.Ceiling, editor.Materials.Definitions[1].Id, out _), Is.True);
            Assert.That(editor.CalculationResult, Is.Null);
        }
        finally
        {
            factory.Resume.Set();
        }

        Assert.That(await pending, Is.Null);
        Assert.That(factory.Last!.Intersections, Is.Positive);
        Assert.That(editor.CalculationResult, Is.Null);

        await editor.CalculateAsync(default);
        var result = editor.CalculationResult!;
        Assert.That(factory.Last!.Intersections, Is.Zero);
        Assert.That(result.Direct[0, 0], Is.EqualTo(400).Within(1e-6));
        Assert.That(result.Reflected[0, 0], Is.Zero);
        Assert.That(result.Total, Is.EqualTo(result.Direct));
    }

    [Test]
    public async Task ChangingQualityUsesTheNewPresetAndRejectsTheOldRequest()
    {
        using var factory = new SceneFactory();
        var room = new Room(4, 4);
        Luminaire[] lights = [new(new(2, 2), Constant, new(2, 0, 0, 0))];
        var editor = new EditorScene(room, lights, factory);
        var surface = new CalculationSurface("Стол", new(1.5, 1.5, 1), 1, 1, false, 0, 1);
        var reflectance = new RgbReflectance(0.6, 0.6, 0.6);
        editor.TrySetMaterial(null, "Белый", reflectance, out _);
        editor.TryAssignMaterial(PhysicalSurfaces.Ceiling, editor.Materials.Definitions[0].Id, out _);
        editor.TrySetSurface(null, surface, out _);
        var state = editor.StateId;
        var grid = surface.CreateGrid();

        Assert.That(editor.SelectedReflectionQuality, Is.EqualTo(ReflectionQuality.Fast));
        await editor.CalculateAsync(default);
        var preview = editor.CalculationResult!;
        factory.Pause = true;
        var pending = editor.CalculateAsync(default);
        try
        {
            await factory.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(editor.SelectReflectionQuality(ReflectionQuality.Accurate), Is.True);
            Assert.That(editor.CalculationResult, Is.Null);
            Assert.That(editor.StateId, Is.EqualTo(state));
            Assert.That(editor.IsDirty, Is.True);
        }
        finally
        {
            factory.Resume.Set();
        }

        Assert.That(await pending, Is.Null);
        Assert.That(editor.CalculationResult, Is.Null);
        await editor.CalculateAsync(default);
        var accurate = editor.CalculationResult!;

        using var visibility = DiffuseReflectionTests.CreateScene(room, []);
        var materials = new Dictionary<Guid, RgbReflectance> { [PhysicalSurfaces.Ceiling] = reflectance };
        var explicitPreview = DiffuseReflections.Prepare(room, lights, (IRayIntersections)visibility, materials,
            new(50_000, 50, 16, 8), default).At(grid.At(0.5, 0.5), grid.Normal).Sum;
        var explicitAccurate = DiffuseReflections.Prepare(room, lights, (IRayIntersections)visibility, materials,
            new(160_000, 100, 32, 16), default).At(grid.At(0.5, 0.5), grid.Normal).Sum;
        Assert.Multiple(() =>
        {
            Assert.That(editor.ResultGrid, Is.EqualTo(grid));
            Assert.That(accurate.Direct, Is.EqualTo(preview.Direct));
            Assert.That(preview.Reflected[0, 0], Is.EqualTo(explicitPreview).Within(1e-9));
            Assert.That(accurate.Reflected[0, 0], Is.EqualTo(explicitAccurate).Within(1e-9));
            Assert.That(explicitAccurate, Is.Not.EqualTo(explicitPreview).Within(1e-9));
        });
    }

    private sealed class SceneFactory : IRayVisibilityFactory, IDisposable
    {
        public bool Pause { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Resume { get; } = new();
        public TrackingScene? Last { get; private set; }

        public IRayVisibility Create(Room room, IReadOnlyList<InteriorElement> elements, CancellationToken cancellation = default)
        {
            if (Pause)
            {
                Started.TrySetResult();
                if (!Resume.Wait(TimeSpan.FromSeconds(5), cancellation))
                    throw new TimeoutException();
            }

            return Last = new TrackingScene(DiffuseReflectionTests.CreateScene(room, elements));
        }

        public void Dispose() => Resume.Dispose();
    }

    private sealed class TrackingScene(IRayVisibility scene) : IRayVisibility, IRayIntersections
    {
        public int Intersections { get; private set; }

        public RaySurfaceHit? Intersect(ScenePoint origin, ScenePoint direction)
        {
            Intersections++;
            return ((IRayIntersections)scene).Intersect(origin, direction);
        }

        public bool IsBlocked(ScenePoint source, ScenePoint target) => scene.IsBlocked(source, target);

        public void Dispose() => scene.Dispose();
    }
}
