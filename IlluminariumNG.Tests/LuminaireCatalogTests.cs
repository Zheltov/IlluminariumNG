using System.Numerics;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class LuminaireCatalogTests
{
    [Test]
    public void CreatesVersionedCatalogAndReopensModelsWithSameName()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "catalog.db");
            var catalog = new SqliteLuminaireCatalog(path);
            Assert.That(catalog.Load(), Is.Empty);
            var first = Model();
            var second = Model();
            catalog.Add(first);
            catalog.Add(second);

            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var version = connection.CreateCommand();
            version.CommandText = "PRAGMA user_version";
            Assert.That(version.ExecuteScalar(), Is.EqualTo(1L));

            var models = new SqliteLuminaireCatalog(path).Load();
            Assert.That(models.Select(model => model.Id), Is.EqualTo(new[] { first.Id, second.Id }));
            Assert.That(models[0].Name, Is.EqualTo(first.Name));
            Assert.That(models[0].Manufacturer, Is.EqualTo(first.Manufacturer));
            Assert.That(models[0].Distribution.Vertical, Is.EqualTo(first.Distribution.Vertical));
            Assert.That(models[0].Distribution.Horizontal, Is.EqualTo(first.Distribution.Horizontal));
            Assert.That(models[0].Distribution.Candela, Is.EqualTo(first.Distribution.Candela));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Test]
    public void FailedInsertLeavesPreviousCatalogIntact()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var catalog = new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "catalog.db"));
            var model = Model();
            catalog.Add(model);

            Assert.Throws<SqliteException>(() => catalog.Add(model with { Name = "Замена" }));
            Assert.That(catalog.Load().Single().Name, Is.EqualTo(model.Name));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Test]
    public void PlacesTwoIndependentInstancesAndUndoesOnlyLastPlacement()
    {
        var scene = new EditorScene(new Room(8, 6), []);
        var model = Model();
        var first = new Vector2(2, 3);
        var second = new Vector2(4, 5);

        Assert.That(scene.TryAddLight(model.Distribution, first), Is.True);
        Assert.That(scene.TryAddLight(model.Distribution, second), Is.True);
        Assert.That(scene.TryAddLight(model.Distribution, new(-1, 2)), Is.False);
        Assert.That(scene.Lights.Select(light => light.Position), Is.EqualTo(new[] { first, second }));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Lights.Single().Position, Is.EqualTo(first));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Lights, Is.Empty);
        Assert.That(scene.CanUndo, Is.False);
    }

    [TestCase("   ", 2)]
    [TestCase("мОДЕЛЬ", 1)]
    [TestCase("MAKer", 1)]
    [TestCase("missing", 0)]
    public async Task SearchesNameAndManufacturerCaseInsensitively(string query, int count)
    {
        var catalog = new LuminaireCatalogViewModel(new MemoryStore());
        await catalog.Load();
        await catalog.Import("Модель", "Maker", Photometry.Sample);
        await catalog.Import("Другая", "", Photometry.Sample);

        catalog.Search = query;

        Assert.That(catalog.Matches(), Has.Count.EqualTo(count));
    }

    [Test]
    public async Task FailedImportPreservesListSearchAndSelection()
    {
        var store = new MemoryStore();
        var catalog = new LuminaireCatalogViewModel(store);
        await catalog.Import("Модель", "", Photometry.Sample);
        var model = catalog.Selected;
        catalog.Search = "модель";
        store.Fail = true;

        Assert.ThrowsAsync<IOException>(() => catalog.Import("Другая", "", Photometry.Sample));
        Assert.That(catalog.Search, Is.EqualTo("модель"));
        Assert.That(catalog.Selected, Is.SameAs(model));
        Assert.That(catalog.Matches().Single(), Is.SameAs(model));
    }

    private sealed class MemoryStore : ILuminaireCatalogStore
    {
        private readonly List<CatalogModel> _models = [];
        public bool Fail { get; set; }

        public IReadOnlyList<CatalogModel> Load() => _models.ToArray();

        public void Add(CatalogModel model)
        {
            if (Fail)
                throw new IOException();
            _models.Add(model);
        }
    }

    private static CatalogModel Model() => new(Guid.NewGuid(), "Модель", "Производитель", Photometry.Sample);
}
