using System.Text.Json.Nodes;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class ProjectMaterialFileTests
{
    [Test]
    public async Task RoundTripPreservesRgbSharedReferencesAndSurfaceIds()
    {
        var scene = CreateScene();
        var file = new JsonProjectFile();
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "project.lighting.json");
            Assert.That(await scene.SaveAsync(file, path), Is.True);
            await using var stream = File.OpenRead(path);
            var restored = await file.ReadAsync(stream);

            Assert.That(restored.Room!.WallIds, Is.EqualTo(scene.Room.WallIds));
            Assert.That(((MaterialElement)restored.Elements[0]).SurfaceId,
                Is.EqualTo(((MaterialElement)scene.Elements[0]).SurfaceId));
            Assert.That(restored.Surfaces, Is.EqualTo(scene.Surfaces));
            Assert.That(restored.Materials.Definitions, Is.EqualTo(scene.Materials.Definitions));
            Assert.That(restored.Materials.Assignments, Is.EqualTo(scene.Materials.Assignments));

            var reopened = new EditorScene(new Room(2, 2), []);
            reopened.Replace(restored.Room!, restored.Lights, restored.Elements, restored.Surfaces, restored.Materials);
            var shared = restored.Materials.Definitions[0].Id;
            Assert.That(reopened.TrySetMaterial(shared, "Обновлённая краска", new(1, 0.4, 0), out _), Is.True);
            Assert.That(reopened.Materials.AssignedTo(restored.Room!.WallIds[0]), Is.EqualTo(shared));
            Assert.That(reopened.Materials.AssignedTo(restored.Room!.WallIds[1]), Is.EqualTo(shared));
            Assert.That(reopened.Materials.Definitions[0].Reflectance, Is.EqualTo(new RgbReflectance(1, 0.4, 0)));
            Assert.That(reopened.Materials.AssignedTo(PhysicalSurfaces.Ceiling), Is.Not.EqualTo(shared));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [TestCase("materialId")]
    [TestCase("surfaceId")]
    public async Task RejectsUnknownAssignmentReferences(string field)
    {
        var json = await WriteProject(CreateScene().SnapshotProject());
        json["materialAssignments"]![0]![field] = Guid.NewGuid();
        using var stream = ProjectFileTests.Json(json.ToJsonString());
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(stream));
    }

    [Test]
    public async Task RejectsDuplicateSurfaceIdentityAndInvalidChannel()
    {
        var json = await WriteProject(CreateScene().SnapshotProject());
        json["wallIds"]![1] = json["wallIds"]![0]!.DeepClone();
        using var duplicate = ProjectFileTests.Json(json.ToJsonString());
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(duplicate));

        json = await WriteProject(CreateScene().SnapshotProject());
        json["materials"]![0]!["b"] = 1.01;
        using var invalid = ProjectFileTests.Json(json.ToJsonString());
        Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(invalid));
    }

    [Test]
    public async Task VersionSevenLoadsGeometryAndGridWithoutMaterials()
    {
        var source = CreateScene().SnapshotProject();
        var json = await WriteProject(source);
        json["formatVersion"] = 7;
        json.Remove("materials");
        json.Remove("materialAssignments");
        json.Remove("wallIds");
        json["elements"]![0]!.AsObject().Remove("surfaceId");
        using var stream = ProjectFileTests.Json(json.ToJsonString());
        var restored = await new JsonProjectFile().ReadAsync(stream);
        Assert.That(restored.Room!.Vertices, Is.EqualTo(source.Room!.Vertices));
        Assert.That(restored.Elements.Single(), Is.TypeOf<BoxObstacle>());
        Assert.That(restored.Surfaces, Is.EqualTo(source.Surfaces));
        Assert.That(restored.Materials.Definitions, Is.Empty);
        Assert.That(restored.Materials.Assignments, Is.Empty);
    }

    [Test]
    public void RejectsVersionEightWithScalarReflectance()
    {
        using var stream = ProjectFileTests.Json(/*lang=json,strict*/ """
            {"formatVersion":8,"height":3,"vertices":[{"x":0,"y":0},{"x":4,"y":0},{"x":0,"y":4}],
             "elements":[],"lights":[],"surfaces":[],"reflectance":{"floor":0.3,"ceiling":0.9,"walls":0.6}}
            """);
        var error = Assert.ThrowsAsync<FormatException>(async () => await new JsonProjectFile().ReadAsync(stream));
        Assert.That(error!.Message, Does.Contain("8"));
    }

    private static EditorScene CreateScene()
    {
        var scene = new EditorScene(new Room(8, 6), []);
        var obstacle = new BoxObstacle(new(4, 3), new(5, 4), 1);
        Assert.That(scene.TrySetElement(null, obstacle, out _), Is.True);
        Assert.That(scene.TrySetSurface(null, new("Стол", new(1, 1, 0.8), 2, 1, false, 0, 0.4), out _), Is.True);
        Assert.That(scene.TrySetMaterial(null, "Синяя краска", new(0.1, 0.2, 0.65), out _), Is.True);
        Assert.That(scene.TrySetMaterial(null, "Потолок белый", new(0.9, 0.9, 1), out _), Is.True);
        var materials = scene.Materials.Definitions;
        Assert.That(scene.TryAssignMaterial(scene.Room.WallIds[0], materials[0].Id, out _), Is.True);
        Assert.That(scene.TryAssignMaterial(scene.Room.WallIds[1], materials[0].Id, out _), Is.True);
        Assert.That(scene.TryAssignMaterial(PhysicalSurfaces.Ceiling, materials[1].Id, out _), Is.True);
        Assert.That(scene.TryAssignMaterial(obstacle.SurfaceId, materials[1].Id, out _), Is.True);
        return scene;
    }

    private static async Task<JsonObject> WriteProject(LightingProject project)
    {
        using var stream = new MemoryStream();
        await JsonProjectFile.WriteAsync(stream, project);
        stream.Position = 0;
        return JsonNode.Parse(stream)!.AsObject();
    }
}
