using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class MaterialCatalogTests
{
    [Test]
    public async Task OverlappingLoadsAndSavePublishLatestSnapshot()
    {
        using var store = new DelayedStore();
        var catalog = new MaterialCatalogViewModel(store);
        var first = catalog.Load();
        Assert.That(store.Started.Wait(TimeSpan.FromSeconds(5)), Is.True);
        var sample = new CatalogMaterial("Новая", new(0.1, 0.2, 0.3));
        var save = catalog.Save(sample);
        var second = catalog.Load();
        store.Resume.Set();
        await Task.WhenAll(first, save, second);
        Assert.That(catalog.Matches("НОВ"), Is.EqualTo(new[] { sample }));
        Assert.That(store.MaxConcurrent, Is.EqualTo(1));
    }

    private sealed class DelayedStore : IMaterialCatalogStore, IDisposable
    {
        private readonly List<CatalogMaterial> _entries = [];
        private int _active;
        private int _loads;
        public int MaxConcurrent { get; private set; }
        public ManualResetEventSlim Started { get; } = new();
        public ManualResetEventSlim Resume { get; } = new();

        public IReadOnlyList<CatalogMaterial> Load()
        {
            Enter();
            try
            {
                if (Interlocked.Increment(ref _loads) == 1)
                {
                    Started.Set();
                    if (!Resume.Wait(TimeSpan.FromSeconds(5)))
                        throw new TimeoutException();
                }

                return [.. _entries];
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        public bool Add(CatalogMaterial material)
        {
            Enter();
            try
            {
                _entries.Add(material);
                return true;
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        private void Enter()
        {
            var active = Interlocked.Increment(ref _active);
            MaxConcurrent = Math.Max(MaxConcurrent, active);
        }

        public void Dispose()
        {
            Started.Dispose();
            Resume.Dispose();
        }
    }
    [Test]
    public async Task PersistsExactEntriesAndSearchesCyrillicWithoutCase()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "materials.db");
            var store = new SqliteMaterialCatalog(path);
            var paint = new CatalogMaterial("Синяя краска", new(0, 0.123456789012345, 1));

            Assert.That(store.Add(paint), Is.True);
            Assert.That(store.Add(paint), Is.False);
            Assert.That(store.Add(paint with { Name = "синяя краска" }), Is.True);
            Assert.That(store.Add(paint with { Reflectance = new(0, 0.3, 1) }), Is.True);
            Assert.That(store.Add(paint with { Name = "Штукатурка" }), Is.True);

            var reopened = new MaterialCatalogViewModel(new SqliteMaterialCatalog(path));
            await reopened.Load();
            Assert.That(reopened.Matches("  СИНяЯ  "), Is.EqualTo(new CatalogMaterial[]
            {
                new(paint.Name, paint.Reflectance),
                new("синяя краска", paint.Reflectance),
                new(paint.Name, new(0, 0.3, 1))
            }));
            Assert.That(reopened.Matches("плитка"), Is.Empty);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Test]
    public void ReportsDatabaseReadAndWriteFailuresAsIoErrors()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "invalid.db");
            File.WriteAllText(path, "invalid database");
            var store = new SqliteMaterialCatalog(path);

            Assert.That(() => store.Load(), Throws.TypeOf<IOException>());
            Assert.That(() => store.Add(new("Краска", new(0, 0.5, 1))), Throws.TypeOf<IOException>());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Test]
    public async Task ImportReusesExactMatchAndProjectsKeepIndependentCopies()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "materials.db");
            var catalog = new MaterialCatalogViewModel(new SqliteMaterialCatalog(path));
            var source = new EditorScene(new Room(6, 5), []);
            Assert.That(source.TrySetMaterial(null, "Краска", new(0.1, 0.3, 0.6), out _), Is.True);
            var original = source.Materials.Definitions.Single();
            var sourceState = source.StateId;
            await catalog.Save(new(original.Name, original.Reflectance));
            Assert.That(source.StateId, Is.EqualTo(sourceState));
            await catalog.Load();
            var material = catalog.Matches("").Single();

            var target = new EditorScene(new Room(6, 5), []);
            var editor = new MaterialsViewModel(target);
            Assert.That(editor.TryImport(material, out var id, out _), Is.True);
            Assert.That(id, Is.Not.EqualTo(original.Id));
            var targetState = target.StateId;
            Assert.That(editor.TryImport(material, out var sameId, out _), Is.True);
            Assert.That(sameId, Is.EqualTo(id));
            Assert.That(target.StateId, Is.EqualTo(targetState));
            Assert.That(target.TryUndo(), Is.True);
            Assert.That(target.Materials.Definitions, Is.Empty);
            Assert.That(target.CanUndo, Is.False);
            Assert.That(new SqliteMaterialCatalog(path).Load().Single(), Is.EqualTo(material));

            Assert.That(editor.TryImport(material, out id, out _), Is.True);
            editor.SelectSurface(PhysicalSurfaces.Ceiling);
            Assert.That(editor.TryAssign(id, out _), Is.True);
            Assert.That(editor.TrySave(id, "Краска", new(0.4, 0.5, 0.7), out _), Is.True);
            Assert.That(new SqliteMaterialCatalog(path).Load().Single(), Is.EqualTo(material));
            Assert.That(editor.TryImport(material, out var otherId, out _), Is.True);
            Assert.That(otherId, Is.Not.EqualTo(id));

            File.Delete(path);
            using var stream = new MemoryStream();
            await JsonProjectFile.WriteAsync(stream, target.SnapshotProject());
            stream.Position = 0;
            var reopened = await new JsonProjectFile().ReadAsync(stream);
            Assert.That(reopened.Materials.Definitions, Is.EqualTo(target.Materials.Definitions));
            Assert.That(reopened.Materials.AssignedTo(PhysicalSurfaces.Ceiling), Is.EqualTo(id));
            Assert.That(File.Exists(path), Is.False);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
