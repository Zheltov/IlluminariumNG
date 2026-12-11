using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class ProjectMaterialTests
{
    [Test]
    public void ImportAndAssignRejectsInvalidInputsWithoutChangingScene()
    {
        var scene = new EditorScene(new Room(6, 4), []);
        var sample = new CatalogMaterial("Краска", new(0.2, 0.4, 0.6));
        var wall = scene.Room.WallIds[0];
        Assert.That(scene.TryImportAndAssignMaterial(wall, sample, out _), Is.True);
        var materials = scene.Materials;
        var state = scene.StateId;
        var saved = scene.SavedStateId;
        var dirty = scene.IsDirty;
        var canUndo = scene.CanUndo;
        var result = scene.CalculationResult;
        Assert.That(scene.TryImportAndAssignMaterial(Guid.NewGuid(), sample, out _), Is.False);
        Assert.That(scene.TryImportAndAssignMaterial(wall, new("", sample.Reflectance), out _), Is.False);
        Assert.That(scene.TryImportAndAssignMaterial(wall, new("Ошибка", new(double.NaN, 0, 0)), out _), Is.False);
        Assert.That(scene.TryImportAndAssignMaterial(wall, sample, out _), Is.True);
        Assert.That(scene.Materials, Is.SameAs(materials));
        Assert.That(scene.StateId, Is.EqualTo(state));
        Assert.That(scene.SavedStateId, Is.EqualTo(saved));
        Assert.That(scene.IsDirty, Is.EqualTo(dirty));
        Assert.That(scene.CanUndo, Is.EqualTo(canUndo));
        Assert.That(scene.CalculationResult, Is.SameAs(result));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Materials, Is.EqualTo(ProjectMaterials.Empty));
        Assert.That(scene.CanUndo, Is.False);
    }
    [Test]
    public void ImportAndAssignSharesDefinitionAndUndoRestoresBothWalls()
    {
        var scene = new EditorScene(new Room(6, 4), []);
        var walls = scene.Room.WallIds;
        Assert.That(scene.TrySetMaterial(null, "Краска", new(0, 0, 0), out _), Is.True);
        var original = scene.Materials.Definitions.Single();
        Assert.That(scene.TryAssignMaterial(walls[0], original.Id, out _), Is.True);
        var sample = new CatalogMaterial("Краска", new(0.2, 0.4, 0.6));
        var model = new MaterialsViewModel(scene);
        Assert.That(model.TryImportAndAssign(walls[0], sample, out _), Is.True);
        var imported = scene.Materials.AssignedTo(walls[0]);
        Assert.That(imported, Is.Not.EqualTo(original.Id));
        Assert.That(model.TryImportAndAssign(walls[1], sample, out _), Is.True);
        Assert.That(scene.Materials.AssignedTo(walls[1]), Is.EqualTo(imported));
        Assert.That(scene.Materials.Definitions, Has.Length.EqualTo(2));
        var state = scene.StateId;
        Assert.That(model.TryImportAndAssign(walls[1], sample, out _), Is.True);
        Assert.That(scene.StateId, Is.EqualTo(state));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Materials.AssignedTo(walls[1]), Is.Null);
        Assert.That(scene.Materials.AssignedTo(walls[0]), Is.EqualTo(imported));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Materials.AssignedTo(walls[0]), Is.EqualTo(original.Id));
        Assert.That(scene.Materials.Definitions, Has.Length.EqualTo(1));
    }

    [Test]
    public void ImportAndAssignPreservesSecondMatchingDefinition()
    {
        var scene = new EditorScene(new Room(6, 4), []);
        var sample = new CatalogMaterial("Краска", new(0.2, 0.4, 0.6));
        Assert.That(scene.TrySetMaterial(null, sample.Name, sample.Reflectance, out _), Is.True);
        Assert.That(scene.TrySetMaterial(null, sample.Name, sample.Reflectance, out _), Is.True);
        var second = scene.Materials.Definitions[1].Id;
        var wall = scene.Room.WallIds[0];
        Assert.That(scene.TryAssignMaterial(wall, second, out _), Is.True);
        var state = scene.StateId;
        Assert.That(scene.TryImportAndAssignMaterial(wall, sample, out _), Is.True);
        Assert.That(scene.StateId, Is.EqualTo(state));
        Assert.That(scene.Materials.AssignedTo(wall), Is.EqualTo(second));
    }
    [Test]
    public void SharedMaterialEditAndUndoPreserveAssignmentsAndSnapshots()
    {
        var scene = new EditorScene(new Room(6, 4), []);
        var walls = scene.Room.WallIds;
        Assert.That(scene.TrySetMaterial(null, "Краска", new(0, 0.5, 1), out _), Is.True);
        var original = scene.Materials.Definitions.Single();
        Assert.That(scene.TryAssignMaterial(walls[0], original.Id, out _), Is.True);
        Assert.That(scene.TryAssignMaterial(walls[1], original.Id, out _), Is.True);
        var snapshot = scene.SnapshotProject();
        Assert.That(scene.TrySetMaterial(original.Id, "Белая краска", new(0.75, 0.8, 0.85), out _), Is.True);
        Assert.That(scene.Materials.AssignedTo(walls[0]), Is.EqualTo(original.Id));
        Assert.That(scene.Materials.AssignedTo(walls[1]), Is.EqualTo(original.Id));
        Assert.That(scene.Materials.Definitions.Single().Reflectance, Is.EqualTo(new RgbReflectance(0.75, 0.8, 0.85)));
        Assert.That(snapshot.Materials.Definitions.Single(), Is.EqualTo(original));
        Assert.That(scene.IsDirty, Is.True);
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Materials, Is.SameAs(snapshot.Materials));
        Assert.That(scene.TryAssignMaterial(walls[0], null, out _), Is.True);
        Assert.That(scene.Materials.AssignedTo(walls[0]), Is.Null);
        Assert.That(scene.Materials.AssignedTo(walls[1]), Is.EqualTo(original.Id));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Materials, Is.SameAs(snapshot.Materials));
    }

    [TestCase(-0.01)]
    [TestCase(1.01)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void InvalidRgbInAnyChannelLeavesStateUnchanged(double value)
    {
        var scene = new EditorScene(new Room(6, 4), []);
        Assert.That(scene.TrySetMaterial(null, "Краска", new(0, 0.5, 1), out _), Is.True);
        var material = scene.Materials.Definitions.Single();
        var state = scene.StateId;
        foreach (var reflectance in new RgbReflectance[] { new(value, 0, 1), new(0, value, 1), new(0, 1, value) })
        {
            Assert.That(scene.TrySetMaterial(material.Id, "Краска", reflectance, out var error), Is.False);
            Assert.That(error, Is.Not.Null);
        }

        Assert.That(scene.TrySetMaterial(null, "  ", new(0, 0, 0), out _), Is.False);
        Assert.That(scene.TryAssignMaterial(Guid.NewGuid(), material.Id, out _), Is.False);
        Assert.That(scene.TryAssignMaterial(PhysicalSurfaces.Floor, Guid.NewGuid(), out _), Is.False);
        Assert.That(scene.StateId, Is.EqualTo(state));
        Assert.That(scene.Materials.Definitions.Single(), Is.EqualTo(material));
    }
}
