using System.Text;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class PlanUnderlayTests
{
    private sealed class DelayedVisibilityFactory : IRayVisibilityFactory
    {
        public ManualResetEventSlim Started { get; } = new(false);
        public ManualResetEventSlim Resume { get; } = new(false);

        public IRayVisibility Create(Room room, IReadOnlyList<InteriorElement> elements, CancellationToken cancellation = default)
        {
            Started.Set();
            if (!Resume.Wait(TimeSpan.FromSeconds(10), CancellationToken.None))
                throw new TimeoutException();
            return new NoOcclusion();
        }
    }

    private sealed class NoOcclusion : IRayVisibility
    {
        public bool IsBlocked(ScenePoint source, ScenePoint target) => false;
        public void Dispose() { }
    }

    [Test]
    public async Task ImportDuringCalculationPreventsStaleResultAndUndoRestoresScene()
    {
        var factory = new DelayedVisibilityFactory();
        var room = new Room(4, 4);
        var light = new Luminaire(new System.Numerics.Vector2(1, 1), Photometry.Sample);
        var scene = new EditorScene(room, [light], factory);
        var running = scene.CalculateAsync(CancellationToken.None);
        try
        {
            Assert.That(factory.Started.Wait(TimeSpan.FromSeconds(10)), Is.True);
            scene.ImportUnderlay(new([new UnderlayLine(new(0, 0), new(1, 0))]));
            factory.Resume.Set();
            Assert.That(await running, Is.Null);
            Assert.That(scene.CalculationResult, Is.Null);
            Assert.That(scene.TryUndo(), Is.True);
            Assert.That(scene.RoomOrNull, Is.SameAs(room));
            Assert.That(scene.Lights, Has.Count.EqualTo(1));
        }
        finally
        {
            factory.Resume.Set();
        }
    }

    [TestCase(0, 1000)]
    [TestCase(1, 100)]
    [TestCase(2, 1)]
    public void ConvertsUnitsToMeters(int unit, double length)
    {
        var units = (UnderlayUnits)unit;
        var drawing = new UnderlayDrawing([new UnderlayLine(new(0, 0), new(length, 0))], units, []);
        var underlay = PlanUnderlay.FromDrawing(drawing, units);
        Assert.That(((UnderlayLine)underlay.Primitives[0]).End.X, Is.EqualTo(1).Within(1e-9));
    }

    [Test]
    public void UndoRestoresUnderlayAndSavedState()
    {
        var scene = new EditorScene(new Room(4, 4), []);
        scene.SetUnderlay(new([new UnderlayLine(new(0, 0), new(1, 0))]));
        Assert.That(scene.IsDirty, Is.True);
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Underlay, Is.Null);
        Assert.That(scene.IsDirty, Is.False);
    }

    [Test]
    public async Task UndoRestoresReplacementSettingsAndDeletion()
    {
        var scene = new EditorScene(new Room(4, 4), []);
        var original = new PlanUnderlay([new UnderlayLine(new(0, 0), new(1, 0))]);
        var replacement = new PlanUnderlay([new UnderlayLine(new(3, 4), new(5, 6))]);
        scene.SetUnderlay(original);
        var path = Path.Combine(Path.GetTempPath(), $"underlay-{Guid.NewGuid():N}.json");
        try
        {
            Assert.That(await scene.SaveAsync(new JsonProjectFile(), path), Is.True);
            scene.SetUnderlay(replacement);
            scene.SetUnderlay(replacement with { OffsetX = 3, OffsetY = 5, Rotation = 30, Visible = false });
            scene.SetUnderlay(null);
            Assert.That(scene.TryUndo(), Is.True);
            Assert.That(scene.Underlay!.Visible, Is.False);
            Assert.That(scene.TryUndo(), Is.True);
            Assert.That(scene.Underlay, Is.EqualTo(replacement));
            Assert.That(scene.TryUndo(), Is.True);
            Assert.That(scene.Underlay, Is.EqualTo(original));
            Assert.That(scene.IsDirty, Is.False);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task UnderlayChangesDoNotAlterSceneOrCurrentCalculation()
    {
        var room = new Room(4, 4);
        var scene = new EditorScene(room, []);
        await scene.CalculateAsync(CancellationToken.None);
        var result = scene.CalculationResult;
        var revision = scene.Revision;
        scene.SetUnderlay(new([new UnderlayLine(new(0, 0), new(1, 0))]));
        scene.SetUnderlay(scene.Underlay! with { Visible = false });
        Assert.That(scene.Room, Is.SameAs(room));
        Assert.That(scene.Revision, Is.EqualTo(revision));
        Assert.That(scene.CalculationResult, Is.SameAs(result));
    }

    [Test]
    public async Task ProjectRoundTripPreservesUnderlay()
    {
        var original = new PlanUnderlay([new UnderlayLine(new(1, 2), new(3, 4)),
            new UnderlayArc(new(0, 0), new(1, 0), new(0, 2), 0, Math.PI)], 4, 5, 45, false);
        var project = new LightingProject(new Room(4, 4), []) { Underlay = original };
        using var stream = new MemoryStream();
        await JsonProjectFile.WriteAsync(stream, project);
        stream.Position = 0;
        var loaded = await new JsonProjectFile().ReadAsync(stream);
        Assert.That(loaded.Underlay, Is.Not.Null);
        Assert.That(loaded.Underlay!.Primitives, Is.EqualTo(original.Primitives));
        Assert.That((loaded.Underlay.OffsetX, loaded.Underlay.OffsetY, loaded.Underlay.Rotation, loaded.Underlay.Visible),
            Is.EqualTo((4d, 5d, 45d, false)));
    }

    [Test]
    public async Task VersionNineProjectLoadsWithoutUnderlay()
    {
        using var stream = new MemoryStream();
        await JsonProjectFile.WriteAsync(stream, new LightingProject(new Room(4, 4), []));
        var json = Encoding.UTF8.GetString(stream.ToArray()).Replace("\"formatVersion\": 11", "\"formatVersion\": 9");
        using var oldProject = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var loaded = await new JsonProjectFile().ReadAsync(oldProject);
        Assert.That(loaded.Underlay, Is.Null);
        Assert.That(loaded.Room!.Width, Is.EqualTo(4));
    }

    [Test]
    public async Task ImportClearsSceneAndUndoRestoresPreviousState()
    {
        var room = new Room(4, 4);
        var light = new Luminaire(new System.Numerics.Vector2(1, 1), Photometry.Sample);
        var scene = new EditorScene(room, [light]);
        var original = new PlanUnderlay([new UnderlayLine(new(1, 1), new(2, 1))]);
        scene.SetUnderlay(original);
        Assert.That(scene.TrySetElement(null, new BoxObstacle(new(2, 2), new(3, 3), 1), out _), Is.True);
        Assert.That(scene.TrySetSurface(null, new CalculationSurface("Тест", new(0, 0, 0.8), 2, 2, false, 0, 0.25), out _), Is.True);
        Assert.That(scene.TrySetMaterial(null, "Тест", new(0.5, 0.5, 0.5), out _), Is.True);
        var material = scene.Materials.Definitions.Single();
        Assert.That(scene.TryAssignMaterial(PhysicalSurfaces.Floor, material.Id, out _), Is.True);
        var savedPath = Path.Combine(Path.GetTempPath(), $"underlay-before-import-{Guid.NewGuid():N}.json");
        try
        {
            Assert.That(await scene.SaveAsync(new JsonProjectFile(), savedPath), Is.True);
        }
        finally
        {
            File.Delete(savedPath);
        }

        var oldRevision = scene.Revision;
        var imported = new PlanUnderlay([new UnderlayLine(new(0, 0), new(3, 0))]);
        scene.ImportUnderlay(imported);
        Assert.That(scene.RoomOrNull, Is.Null);
        Assert.That(scene.Lights, Is.Empty);
        Assert.That(scene.Elements, Is.Empty);
        Assert.That(scene.Surfaces, Is.Empty);
        Assert.That(scene.Materials.Definitions, Is.Empty);
        Assert.That(scene.TryPublishResult(oldRevision, new double[1, 1]), Is.False);
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.RoomOrNull, Is.SameAs(room));
        Assert.That(scene.Lights, Has.Count.EqualTo(1));
        Assert.That(scene.Elements, Has.Count.EqualTo(1));
        Assert.That(scene.Surfaces, Has.Count.EqualTo(1));
        Assert.That(scene.Materials.AssignedTo(PhysicalSurfaces.Floor), Is.EqualTo(material.Id));
        Assert.That(scene.Underlay, Is.EqualTo(original));
        Assert.That(scene.IsDirty, Is.False);
    }

    [Test]
    public async Task EmptySceneRoundTripsAndCanCreateFirstRoom()
    {
        var underlay = new PlanUnderlay([new UnderlayLine(new(0, 0), new(3, 0))]);
        using var stream = new MemoryStream();
        await JsonProjectFile.WriteAsync(stream, new LightingProject(null, []) { Underlay = underlay });
        stream.Position = 0;
        var project = await new JsonProjectFile().ReadAsync(stream);
        Assert.That(project.Room, Is.Null);
        Assert.That(project.Underlay!.Primitives, Is.EqualTo(underlay.Primitives));
        var scene = new EditorScene(new Room(4, 4), []);
        scene.Replace(project.Room, project.Lights, project.Elements, project.Surfaces, project.Materials, project.Underlay);
        Assert.That(scene.TryApplyOutline([new(0, 0), new(3, 0), new(3, 2), new(0, 2)], 2.8, out var error), Is.True, error);
        Assert.That(scene.RoomOrNull, Is.Not.Null);
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.RoomOrNull, Is.Null);
    }

    [Test]
    public async Task VersionTenUnderlayIsPreservedAfterUpgrade()
    {
        var underlay = new PlanUnderlay([new UnderlayLine(new(1, 2), new(3, 4))], 5, 6, 45, false);
        using var current = new MemoryStream();
        await JsonProjectFile.WriteAsync(current, new LightingProject(new Room(4, 4), []) { Underlay = underlay });
        var json = Encoding.UTF8.GetString(current.ToArray()).Replace("\"formatVersion\": 11", "\"formatVersion\": 10");
        using var old = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var project = await new JsonProjectFile().ReadAsync(old);
        Assert.That(project.Underlay!.Primitives, Is.EqualTo(underlay.Primitives));
        Assert.That((project.Underlay.OffsetX, project.Underlay.OffsetY, project.Underlay.Rotation, project.Underlay.Visible),
            Is.EqualTo((5d, 6d, 45d, false)));
        using var upgraded = new MemoryStream();
        await JsonProjectFile.WriteAsync(upgraded, project);
        upgraded.Position = 0;
        var reopened = await new JsonProjectFile().ReadAsync(upgraded);
        Assert.That(reopened.Underlay!.Primitives, Is.EqualTo(underlay.Primitives));
        Assert.That((reopened.Underlay.OffsetX, reopened.Underlay.OffsetY, reopened.Underlay.Rotation, reopened.Underlay.Visible),
            Is.EqualTo((5d, 6d, 45d, false)));
    }

    [Test]
    public async Task EmptySceneRejectsStoredLight()
    {
        using var stream = new MemoryStream();
        await JsonProjectFile.WriteAsync(stream, new LightingProject(null, []));
        var json = Encoding.UTF8.GetString(stream.ToArray()).Replace("\"lights\": []", "\"lights\": [null]");
        using var malformed = new MemoryStream(Encoding.UTF8.GetBytes(json));
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(malformed));
    }

    [Test]
    public void RejectsInvalidUnderlayJson()
    {
        const string json = /*lang=json,strict*/ """{"formatVersion":10,"height":2.8,"vertices":[{"x":0,"y":0},{"x":4,"y":0},{"x":4,"y":4},{"x":0,"y":4}],"lights":[],"elements":[],"surfaces":[],"wallIds":["00000000-0000-0000-0000-000000000001","00000000-0000-0000-0000-000000000002","00000000-0000-0000-0000-000000000003","00000000-0000-0000-0000-000000000004"],"materials":[],"materialAssignments":[],"underlay":{"offsetX":0,"offsetY":0,"rotation":0,"visible":true,"primitives":[{"type":"line"}]}}""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(stream));
        using var nonFinite = new MemoryStream(Encoding.UTF8.GetBytes(json.Replace("\"offsetX\":0", "\"offsetX\":1e999")));
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(nonFinite));
    }
}
