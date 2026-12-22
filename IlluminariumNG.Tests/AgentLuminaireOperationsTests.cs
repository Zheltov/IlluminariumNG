using System.Numerics;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class AgentLuminaireOperationsTests
{
    [Test]
    public void SnapshotSeparatesInstancesAndDoesNotChangeWithScene()
    {
        var scene = new EditorScene(new Room(8, 6),
            [new(new(2, 2), Photometry.Sample), new(new(4, 4), Photometry.Sample)]);
        var operations = new AgentLuminaireOperations(scene, new MemoryCatalog());
        var snapshot = operations.ReadScene();
        Assert.That(snapshot.Lights, Has.Length.EqualTo(2));
        Assert.That(snapshot.Lights[0].Reference, Is.Not.EqualTo(snapshot.Lights[1].Reference));
        Assert.That(snapshot.Lights[0].Reference.Version, Is.EqualTo(snapshot.Version));
        Assert.That(snapshot.Room!.Height, Is.EqualTo(Room.MountHeight));
        Assert.That(scene.TryMoveLight(0, new(3, 2), false), Is.True);
        Assert.That(snapshot.Lights[0].Position.X, Is.EqualTo(2));
        Assert.That(snapshot.Room.Vertices[1], Is.EqualTo(new RoomPoint(8, 0)));
        Assert.That(operations.ReadScene().Version, Is.Not.EqualTo(snapshot.Version));
        scene.Replace(null, []);
        Assert.That(operations.ReadScene().Room, Is.Null);
    }

    [TestCase("", 2)]
    [TestCase("  ", 2)]
    [TestCase("мОДЕЛЬ", 1)]
    [TestCase("maker", 1)]
    [TestCase("absent", 0)]
    public void SearchReturnsCatalogMetadata(string query, int count)
    {
        var catalog = new MemoryCatalog();
        var first = new CatalogModel(Guid.NewGuid(), "Модель", "Maker", Photometry.Sample);
        catalog.Add(first);
        catalog.Add(new CatalogModel(Guid.NewGuid(), "Другая", "", Photometry.Sample));
        var result = new AgentLuminaireOperations(new EditorScene(new Room(8, 6), []), catalog).SearchModels(query);
        Assert.That(result, Has.Count.EqualTo(count));
        if (query is "мОДЕЛЬ" or "maker")
            Assert.That(result.Single(), Is.EqualTo(new AgentCatalogModel(first.Id, first.Name, first.Manufacturer)));
    }

    [Test]
    public void RejectsStaleSnapshotsAfterEditUndoAndReplacement()
    {
        var scene = Scene();
        var operations = new AgentLuminaireOperations(scene, new MemoryCatalog());
        var snapshot = operations.ReadScene();
        Assert.That(scene.TryMoveLight(0, new(3, 2), false), Is.True);
        Assert.That(operations.TryApply(snapshot.Version, [], [], out var error), Is.False);
        Assert.That(error, Does.Contain("устарел"));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(operations.TryApply(snapshot.Version, [], [], out error), Is.False);
        Assert.That(error, Does.Contain("устарел"));
        var beforeReplace = operations.ReadScene();
        scene.Replace(new Room(8, 6), []);
        Assert.That(operations.TryApply(beforeReplace.Version, [], [], out error), Is.False);
        Assert.That(error, Does.Contain("устарел"));
    }

    [Test]
    public void RejectsBatchDuringGestureWithoutDisruptingUndo()
    {
        var scene = Scene();
        var operations = new AgentLuminaireOperations(scene, new MemoryCatalog());
        scene.BeginGesture();
        scene.TryMoveLight(0, new(3, 2), false);
        var snapshot = operations.ReadScene();
        Assert.That(operations.TryApply(snapshot.Version, [], [], out var error), Is.False);
        Assert.That(error, Does.Contain("жест"));
        Assert.That(scene.Lights[0].Position, Is.EqualTo(new Vector2(3, 2)));
        scene.EndGesture();
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Lights[0].Position, Is.EqualTo(new Vector2(2, 2)));
        Assert.That(scene.CanUndo, Is.False);
    }

    [Test]
    public void AddsAndUpdatesAsOneUndoableEdit()
    {
        var scene = Scene();
        var catalog = new MemoryCatalog();
        var model = new CatalogModel(Guid.NewGuid(), "Model", "Maker", Photometry.Sample);
        catalog.Add(model);
        var operations = new AgentLuminaireOperations(scene, catalog);
        var before = operations.ReadScene();
        var result = new double[1, 1];
        scene.TryPublishResult(scene.Revision, result);
        Assert.That(operations.TryApply(before.Version,
            [new(model.Id, new(0, 0), new(null, -30, 180, 365)), new(model.Id, new(8, 6), new(2, 0, 0, 0))],
            [new(before.Lights[0].Reference, new(3, 3), new(2, 20, 30, 40))], out var error), Is.True, error);
        Assert.That(scene.Lights, Has.Count.EqualTo(4));
        Assert.That(scene.Lights[1].Position, Is.EqualTo(new Vector2(4, 4)));
        Assert.That(scene.Lights[2].Placement, Is.EqualTo(new LuminairePlacement(null, 330, 180, 5)));
        Assert.That(scene.Lights[2].Distribution.Candela, Is.EqualTo(model.Distribution.Candela));
        Assert.That(scene.Result, Is.Null);
        Assert.That(scene.IsDirty, Is.True);
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Lights, Has.Count.EqualTo(2));
        Assert.That(scene.Lights[0].Position, Is.EqualTo(new Vector2(2, 2)));
        Assert.That(scene.Result, Is.Null);
        Assert.That(scene.IsDirty, Is.False);
        Assert.That(scene.CanUndo, Is.False);
    }

    [TestCase(-1, 2, 2, 0, 0, 0)]
    [TestCase(float.NaN, 2, 2, 0, 0, 0)]
    [TestCase(2, 2, 0, 0, 0, 0)]
    [TestCase(2, 2, 3, 0, 0, 0)]
    [TestCase(2, 2, 2, double.PositiveInfinity, 0, 0)]
    [TestCase(2, 2, 2, 0, 181, 0)]
    [TestCase(2, 2, 2, 0, 0, double.NaN)]
    public void InvalidSecondAdditionRejectsEntireBatch(float x, float y, double height, double azimuth, double tilt, double roll)
    {
        var scene = Scene();
        var catalog = new MemoryCatalog();
        var model = new CatalogModel(Guid.NewGuid(), "Model", "", Photometry.Sample);
        catalog.Add(model);
        var operations = new AgentLuminaireOperations(scene, catalog);
        var snapshot = operations.ReadScene();
        var result = new double[1, 1];
        scene.TryPublishResult(scene.Revision, result);
        Assert.That(operations.TryApply(snapshot.Version,
            [new(model.Id, new(1, 1), default), new(model.Id, new(x, y), new(height, azimuth, tilt, roll))],
            [], out var error), Is.False);
        Assert.That(error, Is.Not.Null);
        Assert.That(scene.Lights, Has.Count.EqualTo(2));
        Assert.That(scene.CanUndo, Is.False);
        Assert.That(scene.IsDirty, Is.False);
        Assert.That(scene.Result, Is.SameAs(result));
    }

    [Test]
    public void UnknownModelAndReferencesAreRejectedAndNoOpPreservesResult()
    {
        var scene = Scene();
        var operations = new AgentLuminaireOperations(scene, new MemoryCatalog());
        var snapshot = operations.ReadScene();
        var result = new double[1, 1];
        scene.TryPublishResult(scene.Revision, result);
        Assert.That(operations.TryApply(snapshot.Version, [new(Guid.NewGuid(), new(1, 1), default)], [], out _), Is.False);
        Assert.That(operations.TryApply(snapshot.Version, [], [new(new(snapshot.Version, 99), new(1, 1), default)], out _), Is.False);
        Assert.That(operations.TryApply(snapshot.Version, [], [new(new(Guid.NewGuid(), 0), new(1, 1), default)], out _), Is.False);
        Assert.That(operations.TryApply(snapshot.Version, [], [], out _), Is.True);
        Assert.That(operations.TryApply(snapshot.Version, [],
            [new(snapshot.Lights[0].Reference, snapshot.Lights[0].Position, snapshot.Lights[0].Placement)], out _), Is.True);
        Assert.That(scene.CanUndo, Is.False);
        Assert.That(scene.IsDirty, Is.False);
        Assert.That(scene.Result, Is.SameAs(result));
    }

    [Test]
    public async Task AddedInstancesSurviveSaveAndOpenWithoutCatalog()
    {
        var scene = new EditorScene(new Room(8, 6), []);
        var catalog = new MemoryCatalog();
        var model = new CatalogModel(Guid.NewGuid(), "Model", "Maker", Photometry.Sample);
        catalog.Add(model);
        var operations = new AgentLuminaireOperations(scene, catalog);
        Assert.That(operations.TryApply(operations.ReadScene().Version,
            [new(model.Id, new(1, 2), new(2, 15, 30, 45)),
             new(model.Id, new(4, 5), new(null, 90, 0, 180))], [], out _), Is.True);
        using var stream = new MemoryStream();
        await JsonProjectFile.WriteAsync(stream, scene.SnapshotProject());
        stream.Position = 0;
        var reopened = await new JsonProjectFile().ReadAsync(stream);
        Assert.That(reopened.Lights, Has.Length.EqualTo(2));
        for (var i = 0; i < 2; i++)
        {
            Assert.That(reopened.Lights[i].Position, Is.EqualTo(scene.Lights[i].Position));
            Assert.That(reopened.Lights[i].Placement, Is.EqualTo(scene.Lights[i].Placement));
            Assert.That(reopened.Lights[i].Distribution.Vertical, Is.EqualTo(model.Distribution.Vertical));
            Assert.That(reopened.Lights[i].Distribution.Horizontal, Is.EqualTo(model.Distribution.Horizontal));
            Assert.That(reopened.Lights[i].Distribution.Candela, Is.EqualTo(model.Distribution.Candela));
        }
    }

    private static EditorScene Scene() => new(new Room(8, 6),
        [new(new(2, 2), Photometry.Sample), new(new(4, 4), Photometry.Sample)]);

    private sealed class MemoryCatalog : ILuminaireCatalogStore
    {
        private readonly List<CatalogModel> _models = [];
        public IReadOnlyList<CatalogModel> Load() => [.. _models];
        public void Add(CatalogModel model) => _models.Add(model);
    }
}
