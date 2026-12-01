using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class ProjectMaterialGeometryTests
{
    [TestCase(0)]
    [TestCase(3)]
    public void SplittingWallInheritsMaterialOnlyForAnExplicitInsertion(int wall)
    {
        var original = new Room(8, 6);
        var vertices = original.Vertices.ToList();
        var span = original.Wall(wall);
        vertices.Insert(wall + 1, span.At(span.Length / 2));
        var scene = new EditorScene(original, []);
        var material = AddMaterial(scene, "Стены");
        Assert.That(scene.TryAssignMaterial(original.WallIds[wall], material, out _), Is.True);

        Assert.That(scene.TryApplyOutline(vertices, original.Height, out var error, new(OutlineVertexEdit.Insert, wall)),
            Is.True, error);
        Assert.That(scene.Room.WallIds[wall], Is.EqualTo(original.WallIds[wall]));
        Assert.That(scene.Room.WallIds[wall + 1], Is.Not.EqualTo(original.WallIds[wall]));
        Assert.That(scene.Materials.AssignedTo(scene.Room.WallIds[wall]), Is.EqualTo(material));
        Assert.That(scene.Materials.AssignedTo(scene.Room.WallIds[wall + 1]), Is.EqualTo(material));

        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.TryApplyOutline(vertices, original.Height, out error), Is.True, error);
        Assert.That(scene.Materials.AssignedTo(scene.Room.WallIds[wall]), Is.Null);
        Assert.That(scene.Materials.AssignedTo(scene.Room.WallIds[wall + 1]), Is.Null);
        Assert.That(scene.Materials.Assignments, Is.Empty);
    }

    [TestCase(0, 0)]
    [TestCase(0, 1)]
    [TestCase(1, 2)]
    public void MergingWallsKeepsOnlyACommonAssignmentAndUndoRestoresBoth(int removed, int nextMaterial)
    {
        var room = new Room([new(0, 1), new(0, 0), new(8, 0), new(8, 6), new(0, 6)], 3);
        var scene = new EditorScene(room, []);
        var first = AddMaterial(scene, "Белый");
        var second = AddMaterial(scene, "Серый");
        var expected = nextMaterial switch { 0 => first, 1 => second, _ => (Guid?)null };
        var previous = (removed + room.Vertices.Count - 1) % room.Vertices.Count;
        Assert.That(scene.TryAssignMaterial(room.WallIds[previous], first, out _), Is.True);
        Assert.That(scene.TryAssignMaterial(room.WallIds[removed], expected, out _), Is.True);
        var vertices = room.Vertices.Where((_, index) => index != removed).ToArray();

        Assert.That(scene.TryApplyOutline(vertices, room.Height, out var error, new(OutlineVertexEdit.Remove, removed)),
            Is.True, error);
        var merged = (removed + vertices.Length - 1) % vertices.Length;
        Assert.That(scene.Materials.AssignedTo(scene.Room.WallIds[merged]), Is.EqualTo(nextMaterial == 0 ? first : null));
        Assert.That(scene.Materials.Assignments.ContainsKey(room.WallIds[previous]), Is.False);
        Assert.That(scene.Materials.Assignments.ContainsKey(room.WallIds[removed]), Is.False);
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Materials.AssignedTo(room.WallIds[previous]), Is.EqualTo(first));
        Assert.That(scene.Materials.AssignedTo(room.WallIds[removed]), Is.EqualTo(expected));
    }

    [Test]
    public void MovedAndReversedWallsKeepTheirAssignments()
    {
        var original = new Room(8, 6);
        var scene = new EditorScene(original, []);
        var material = AddMaterial(scene, "Стена");
        Assert.That(scene.TryAssignMaterial(original.WallIds[0], material, out _), Is.True);
        var vertices = original.Vertices.ToArray();
        vertices[0] = new(-1, 0);

        Assert.That(scene.TryApplyOutline(vertices, 3.5, out var error, new(OutlineVertexEdit.Move, 0)), Is.True, error);
        Assert.That(scene.Room.WallIds, Is.EqualTo(original.WallIds));
        Assert.That(scene.TryApplyOutline(vertices.Reverse(), 3.5, out error), Is.True, error);
        Assert.That(scene.Room.WallIds[2], Is.EqualTo(original.WallIds[0]));
        Assert.That(scene.Materials.AssignedTo(scene.Room.WallIds[2]), Is.EqualTo(material));
    }

    [Test]
    public void RejectingChangeToWallWithOpeningPreservesSnapshot()
    {
        var room = new Room(8, 6);
        var scene = new EditorScene(room, []);
        Assert.That(scene.TrySetElement(null, new WallOpening(0, 1, 1, 0, 2), out var error), Is.True, error);
        var material = AddMaterial(scene, "Стена");
        Assert.That(scene.TryAssignMaterial(room.WallIds[0], material, out _), Is.True);
        var state = scene.StateId;
        var materials = scene.Materials;
        var vertices = room.Vertices.ToList();
        vertices.Insert(1, new(4, 0));

        Assert.That(scene.TryApplyOutline(vertices, room.Height, out error, new(OutlineVertexEdit.Insert, 0)), Is.False);
        Assert.That(error, Is.Not.Null);
        Assert.That(scene.Room, Is.SameAs(room));
        Assert.That(scene.StateId, Is.EqualTo(state));
        Assert.That(scene.Materials, Is.SameAs(materials));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Materials.AssignedTo(room.WallIds[0]), Is.Null);
    }

    [Test]
    public void EditingAndDeletingElementsPreservesTheirIdentityAndUndoRestoresAssignment()
    {
        var scene = new EditorScene(new Room(8, 6), []);
        var partition = new Partition(new(1, 2), new(3, 2), 2);
        var obstacle = new BoxObstacle(new(4, 3), new(5, 4), 1);
        Assert.That(scene.TrySetElement(null, partition, out _), Is.True);
        Assert.That(scene.TrySetElement(null, obstacle, out _), Is.True);
        var material = AddMaterial(scene, "Дерево");
        Assert.That(scene.TryAssignMaterial(partition.SurfaceId, material, out _), Is.True);
        Assert.That(scene.TryAssignMaterial(obstacle.SurfaceId, material, out _), Is.True);
        Assert.That(scene.TrySetElement(1, new BoxObstacle(obstacle.First, obstacle.Opposite, 1.2), out _), Is.True);
        Assert.That(((BoxObstacle)scene.Elements[1]).SurfaceId, Is.EqualTo(obstacle.SurfaceId));

        scene.RemoveElement(0);
        Assert.That(scene.Materials.AssignedTo(partition.SurfaceId), Is.Null);
        Assert.That(((BoxObstacle)scene.Elements[0]).SurfaceId, Is.EqualTo(obstacle.SurfaceId));
        Assert.That(scene.Materials.AssignedTo(obstacle.SurfaceId), Is.EqualTo(material));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Elements[0], Is.EqualTo(partition));
        Assert.That(scene.Materials.AssignedTo(partition.SurfaceId), Is.EqualTo(material));
    }

    private static Guid AddMaterial(EditorScene scene, string name)
    {
        Assert.That(scene.TrySetMaterial(null, name, new(0.1, 0.2, 0.3), out var error), Is.True, error);
        return scene.Materials.Definitions[^1].Id;
    }
}
