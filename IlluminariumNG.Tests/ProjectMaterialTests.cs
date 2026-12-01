using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class ProjectMaterialTests
{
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
