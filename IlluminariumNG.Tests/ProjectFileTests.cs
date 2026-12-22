using System.Numerics;
using System.Text;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class ProjectFileTests
{
    private const string Legacy = /*lang=json,strict*/ """
        {"formatVersion":1,"width":8,"depth":6,"lights":[
          {"x":2,"y":2,"vertical":[0,90],"horizontal":[0],"candela":[[780,0]]}]}
        """;

    internal static MemoryStream Json(string json) => new(Encoding.UTF8.GetBytes(json));

    [Test]
    public async Task ReadsLegacyRectangleWithOriginalPhotometry()
    {
        using var legacy = Json(Legacy);
        var project = await new JsonProjectFile().ReadAsync(legacy);
        Assert.That(project.Room!.Vertices, Is.EqualTo(new Room(8, 6).Vertices));
        Assert.That(project.Room!.Height, Is.EqualTo(2.8));
        AssertLamp(project.Lights.Single());
        Assert.That(project.Lights.Single().Placement, Is.EqualTo(default(LuminairePlacement)));
        Assert.That(project.Elements, Is.Empty);
        Assert.That(project.Materials, Is.SameAs(ProjectMaterials.Empty));
    }

    [Test]
    public async Task LegacyProjectCanSaveTwoIndependentlyEditedInstances()
    {
        using var legacy = Json(Legacy);
        var source = await new JsonProjectFile().ReadAsync(legacy);
        var scene = new EditorScene(source.Room!, source.Lights);
        Assert.That(scene.TryAddLight(source.Lights[0].Distribution, new(4, 3)), Is.True);
        Assert.That(scene.TrySetLightProperties(0, new(1.123f, 2.345f), new(2, 35, 45, 55), out _), Is.True);
        Assert.That(scene.TrySetLightProperties(1, new(4.125f, 3.375f), new(null, 150, 90, 25), out _), Is.True);
        using var saved = new MemoryStream();
        await JsonProjectFile.WriteAsync(saved, scene.SnapshotProject());
        saved.Position = 0;
        var reopened = await new JsonProjectFile().ReadAsync(saved);
        Assert.That(reopened.Lights.Select(light => light.Position), Is.EqualTo(scene.Lights.Select(light => light.Position)));
        Assert.That(reopened.Lights.Select(light => light.Placement), Is.EqualTo(scene.Lights.Select(light => light.Placement)));
    }

    [Test]
    public async Task CurrentVersionRoundTripPreservesGeometryAndPhotometry()
    {
        using var legacy = Json(Legacy);
        var source = await new JsonProjectFile().ReadAsync(legacy);
        var points = RoomTests.Concave();
        using var file = new MemoryStream();
        InteriorElement[] elements =
        [
            new WallOpening(0, 1, 0.9, 0, 2),
            new Partition(new(0, 1), new(2, 1), 2.5) { Openings = [new(0.5, 0.9, 0, 2)] },
            new BoxObstacle(new(0.25, 3), new(1.5, 4), 1)
        ];
        await JsonProjectFile.WriteAsync(file, new LightingProject(new Room(points, 3.4), source.Lights) { Elements = elements });
        file.Position = 0;
        var project = await new JsonProjectFile().ReadAsync(file);
        Assert.That(project.Room!.Vertices, Is.EqualTo(points));
        Assert.That(project.Room!.Height, Is.EqualTo(3.4));
        Assert.That(project.Elements.OfType<WallOpening>(), Is.EqualTo(elements.OfType<WallOpening>()));
        Assert.That(project.Elements.OfType<BoxObstacle>(), Is.EqualTo(elements.OfType<BoxObstacle>()));
        var actual = project.Elements.OfType<Partition>().Single();
        var expected = elements.OfType<Partition>().Single();
        Assert.That(actual with { Openings = expected.Openings }, Is.EqualTo(expected));
        Assert.That(actual.Openings, Is.EqualTo(expected.Openings));
        AssertLamp(project.Lights.Single());
    }

    [Test]
    public async Task CatalogInstancesKeepPhotometryAndIlluminanceWithoutCatalogOrIes()
    {
        var directory = Directory.CreateTempSubdirectory();
        using var projectFile = new MemoryStream();
        var scene = new EditorScene(new Room(8, 6), []);
        try
        {
            var iesPath = Path.Combine(directory.FullName, "fixture.ies");
            await File.WriteAllTextAsync(iesPath, IesPhotometryReaderTests.PhotometricData);
            var (Name, Manufacturer, Distribution) = IesPhotometryReader.ParseModel(await File.ReadAllTextAsync(iesPath), "fixture.ies");
            var store = new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "catalog.db"));
            store.Add(new CatalogModel(Guid.NewGuid(), Name, Manufacturer, Distribution));
            var distribution = store.Load().Single().Distribution;
            Assert.That(scene.TryAddLight(distribution, new(1, 2)), Is.True);
            Assert.That(scene.TryAddLight(distribution, new(3, 4)), Is.True);
            Assert.That(scene.TrySetLightPlacement(0, new(2.1, 90, 25, 30), out _), Is.True);
            Assert.That(scene.TrySetLightPlacement(1, new(null, 270, 15, 80), out _), Is.True);
            await JsonProjectFile.WriteAsync(projectFile, scene.SnapshotProject());
        }
        finally
        {
            directory.Delete(true);
        }

        projectFile.Position = 0;
        var restored = await new JsonProjectFile().ReadAsync(projectFile);
        for (var i = 0; i < scene.Lights.Count; i++)
        {
            var expectedLight = scene.Lights[i];
            var restoredLight = restored.Lights[i];
            Assert.That(restoredLight.Position, Is.EqualTo(expectedLight.Position));
            Assert.That(restoredLight.Placement, Is.EqualTo(expectedLight.Placement));
            Assert.That(restoredLight.Distribution.Vertical, Is.EqualTo(expectedLight.Distribution.Vertical));
            Assert.That(restoredLight.Distribution.Horizontal, Is.EqualTo(expectedLight.Distribution.Horizontal));
            Assert.That(restoredLight.Distribution.Candela, Is.EqualTo(expectedLight.Distribution.Candela));
        }

        var loadedScene = new EditorScene(restored.Room!, restored.Lights);
        var expected = (await scene.CalculateAsync(CancellationToken.None))!;
        var actual = (await loadedScene.CalculateAsync(CancellationToken.None))!;
        Assert.That(actual.GetLength(0), Is.EqualTo(expected.GetLength(0)));
        Assert.That(actual.GetLength(1), Is.EqualTo(expected.GetLength(1)));
        for (var x = 0; x < expected.GetLength(0); x++)
        {
            for (var y = 0; y < expected.GetLength(1); y++)
                Assert.That(actual[x, y], Is.EqualTo(expected[x, y]).Within(Math.Max(0.000001, 0.000000001 * Math.Abs(expected[x, y]))));
        }
    }

    [TestCase(1, "0 90", "90 270")]
    [TestCase(2, "-90 90", "-90 90")]
    [TestCase(3, "-90 90", "0 90")]
    public async Task CatalogAndProjectPreservePhotometricCoordinates(int type, string vertical, string horizontal)
    {
        var distribution = IesPhotometryReaderTests.ReadTable(type, vertical, horizontal, "100 150 200 250");
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var catalog = new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "catalog.db"));
            catalog.Add(new CatalogModel(Guid.NewGuid(), "Модель", "", distribution));
            var stored = catalog.Load().Single().Distribution;
            Assert.That(stored.Type, Is.EqualTo(distribution.Type));
            Assert.That(stored.Horizontal, Is.EqualTo(distribution.Horizontal));

            using var file = new MemoryStream();
            await JsonProjectFile.WriteAsync(file, new LightingProject(new Room(8, 6), [new(new(2, 2), stored)]));
            file.Position = 0;
            var restored = (await new JsonProjectFile().ReadAsync(file)).Lights.Single().Distribution;
            Assert.That(restored.Type, Is.EqualTo(distribution.Type));
            Assert.That(restored.Vertical, Is.EqualTo(distribution.Vertical));
            Assert.That(restored.Horizontal, Is.EqualTo(distribution.Horizontal));
            Assert.That(restored.Intensity(45, 30), Is.EqualTo(distribution.Intensity(45, 30)).Within(1e-9));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public async Task PreviouslySavedLightsDefaultToCeilingAndZeroAngles(int version)
    {
        using var file = Json(ProjectWithLight(version, ""));
        var project = await new JsonProjectFile().ReadAsync(file);
        Assert.That(project.Lights.Single().Placement, Is.EqualTo(default(LuminairePlacement)));
        Assert.That(project.Materials, Is.SameAs(ProjectMaterials.Empty));
    }

    [TestCase("")]
    [TestCase(""","placement":{"height":0,"azimuth":0,"tilt":0,"roll":0}""")]
    [TestCase(""","placement":{"height":3.1,"azimuth":0,"tilt":0,"roll":0}""")]
    [TestCase(""","placement":{"height":2,"azimuth":0,"tilt":181,"roll":0}""")]
    [TestCase(""","placement":{"height":2,"azimuth":0,"tilt":0}""")]
    public void RejectsInvalidVersionSixPlacement(string placement)
    {
        using var file = Json(ProjectWithLight(6, placement));
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(file));
    }

    private static string ProjectWithLight(int version, string placement) => $$"""
        {"formatVersion":{{version}},"height":3,"vertices":[{"x":0,"y":0},{"x":4,"y":0},{"x":0,"y":4}],
         "elements":[],"lights":[{"x":1,"y":1,"vertical":[0,90],"horizontal":[0],"candela":[[780,0]]{{placement}} }]}
        """;

    [TestCase(/*lang=json,strict*/ """{"formatVersion":15}""")]
    [TestCase(/*lang=json,strict*/ """{"formatVersion":2,"height":3,"vertices":[{"x":0,"y":0},{"x":2,"y":2},{"x":2,"y":0},{"x":0,"y":2}],"lights":[]}""")]
    [TestCase(/*lang=json,strict*/ """{"formatVersion":2,"height":3,"vertices":[{"x":0},{"x":3,"y":0},{"x":0,"y":3}],"lights":[]}""")]
    public void RejectsUnsupportedVersionOrInvalidContour(string document)
    {
        using var file = Json(document);
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(file));
    }

    [Test]
    public async Task ReadsVersionTwoWithEmptyElements()
    {
        using var file = Json(/*lang=json,strict*/ """
            {"formatVersion":2,"height":3,"vertices":[{"x":0,"y":0},{"x":4,"y":0},{"x":0,"y":3}],"lights":[]}
            """);
        var project = await new JsonProjectFile().ReadAsync(file);
        Assert.That(project.Room!.Area, Is.EqualTo(6));
        Assert.That(project.Elements, Is.Empty);
    }

    [TestCase(/*lang=json,strict*/ """{"type":"opening","height":2,"wall":9,"width":1,"offset":1,"bottom":0}""")]
    [TestCase(/*lang=json,strict*/ """{"type":"obstacle","height":2,"start":{"x":1,"y":1},"end":{"x":5,"y":5}}""")]
    [TestCase(/*lang=json,strict*/ """{"type":"partition","height":1,"start":{"x":1},"end":{"x":2,"y":1}}""")]
    public void RejectsMalformedOrInvalidVersionThreeElement(string element)
    {
        using var file = Json($$"""
            {"formatVersion":3,"height":3,"vertices":[{"x":0,"y":0},{"x":4,"y":0},{"x":0,"y":3}],
             "lights":[],"elements":[{{element}}]}
            """);
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(file));
    }

    [Test]
    public async Task ReadsVersionThreePartitionWithoutPartitionOpenings()
    {
        using var file = Json(/*lang=json,strict*/ """
            {"formatVersion":3,"height":3,"vertices":[{"x":0,"y":0},{"x":4,"y":0},{"x":0,"y":3}],
             "lights":[],"elements":[{"type":"opening","height":2,"wall":0,"width":1,"offset":1,"bottom":0},
             {"type":"partition","height":2,"start":{"x":0,"y":1},"end":{"x":2,"y":1}}]}
            """);
        var project = await new JsonProjectFile().ReadAsync(file);
        Assert.That(project.Elements.OfType<WallOpening>().Count(), Is.EqualTo(1));
        Assert.That(project.Elements.OfType<Partition>().Single().Openings, Is.Empty);
    }

    [TestCase(/*lang=json,strict*/ """{"offset":1,"width":1,"bottom":0,"height":3}""")]
    [TestCase(/*lang=json,strict*/ """{"offset":1,"width":1,"height":1}""")]
    public void RejectsInvalidPartitionOpeningInVersionFour(string opening)
    {
        using var file = Json($$"""
            {"formatVersion":4,"height":3,"vertices":[{"x":0,"y":0},{"x":4,"y":0},{"x":0,"y":3}],
             "lights":[],"elements":[{"type":"partition","height":2,"start":{"x":0,"y":1},
             "end":{"x":2,"y":1},"openings":[{{opening}}]}]}
            """);
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(file));
    }

    [Test]
    public void MalformedJsonIsReportedAsAProjectFormatError()
    {
        using var file = Json("{");
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(file));
    }

    private static void AssertLamp(Luminaire lamp)
    {
        Assert.That(lamp.Position, Is.EqualTo(new Vector2(2, 2)));
        Assert.That(lamp.Distribution.Vertical, Is.EqualTo(new double[] { 0, 90 }));
        Assert.That(lamp.Distribution.Horizontal, Is.EqualTo(new double[] { 0 }));
        Assert.That(lamp.Distribution.Candela.Single(), Is.EqualTo(new double[] { 780, 0 }));
    }
}
