using System.Numerics;
using System.Text.Json.Nodes;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class CalculationSurfaceProjectTests
{
    private static readonly CalculationSurface Horizontal = new("Стол", new(1, 1, 0.8), 2, 1, false, 0, 0.4);
    private static readonly CalculationSurface Vertical = new("Стена", new(1, 3, 0), 2, 2, true, 0, 0.3);

    [Test]
    public async Task SelectionInvalidatesInFlightResultWithoutChangingProjectState()
    {
        var scene = new EditorScene(new Room(8, 6), []);
        Assert.That(scene.TrySetSurface(null, Vertical, out _), Is.True);
        var grid = Vertical.CreateGrid();
        var result = await scene.CalculateAsync(default);
        Assert.That(scene.ResultGrid, Is.EqualTo(grid));
        Assert.That(result!.GetLength(0), Is.EqualTo(grid.Columns));

        var revision = scene.Revision;
        var state = scene.StateId;
        scene.SelectSurface(-1);
        Assert.That(scene.Result, Is.Null);
        Assert.That(scene.ResultGrid, Is.Null);
        Assert.That(scene.StateId, Is.EqualTo(state));
        Assert.That(scene.TryPublishResult(revision, result, grid), Is.False);
        Assert.That((await scene.CalculateAsync(default))!.GetLength(0), Is.EqualTo(Illuminance.Columns));
    }

    [Test]
    public void SurfaceEditsAndRemovalUndoTogetherWithSelection()
    {
        var scene = new EditorScene(new Room(8, 6), []);
        Assert.That(scene.TrySetSurface(null, Horizontal, out _), Is.True);
        Assert.That(scene.TrySetSurface(0, Horizontal with { Step = 0 }, out var error), Is.False);
        Assert.That(error, Is.Not.Null);
        Assert.That(scene.TrySetSurface(0, Vertical, out _), Is.True);
        var revision = scene.Revision;
        scene.RemoveSurface(0);
        Assert.That(scene.SelectedSurface, Is.EqualTo(-1));
        Assert.That(scene.TryPublishResult(revision, new double[1, 1]), Is.False);
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Surfaces, Is.EqualTo(new[] { Vertical }));
        Assert.That(scene.SelectedSurface, Is.Zero);
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Surfaces, Is.EqualTo(new[] { Horizontal }));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Surfaces, Is.Empty);
        Assert.That(scene.IsDirty, Is.False);
    }

    [Test]
    public async Task RoundTripKeepsBothSurfacesAndTheirCalculations()
    {
        var source = CreateProject();
        var json = await WriteProject(source);
        using var file = ProjectFileTests.Json(json.ToJsonString());
        var restored = await new JsonProjectFile().ReadAsync(file);
        Assert.That(restored.Surfaces, Is.EqualTo(source.Surfaces));

        foreach (var surface in restored.Surfaces)
        {
            var grid = surface.CreateGrid();
            var expected = Illuminance.Calculate(source.Room!, source.Lights, grid, default);
            Assert.That(Illuminance.Calculate(restored.Room!, restored.Lights, grid, default), Is.EqualTo(expected));
        }
    }

    [Test]
    public async Task VersionSixKeepsLuminairePlacementAndOriginalCalculation()
    {
        var source = CreateProject();
        var json = await WriteProject(source);
        json["formatVersion"] = 6;
        ((JsonObject)json).Remove("surfaces");
        using var file = ProjectFileTests.Json(json.ToJsonString());
        var restored = await new JsonProjectFile().ReadAsync(file);
        Assert.That(restored.Surfaces, Is.Empty);
        Assert.That(restored.Materials, Is.SameAs(ProjectMaterials.Empty));
        Assert.That(restored.Lights[0].Placement, Is.EqualTo(source.Lights[0].Placement));
        Assert.That(Illuminance.Calculate(restored.Room!, restored.Lights, default),
            Is.EqualTo(Illuminance.Calculate(source.Room!, source.Lights, default)));
    }

    [Test]
    public async Task RejectsInvalidStoredGrid()
    {
        var json = await WriteProject(CreateProject());
        json["surfaces"]![0]!["step"] = 0;
        using var file = ProjectFileTests.Json(json.ToJsonString());
        Assert.That(async () => await new JsonProjectFile().ReadAsync(file), Throws.TypeOf<FormatException>());
    }

    private static LightingProject CreateProject() =>
        new(new Room(8, 6), [new Luminaire(new Vector2(2, 2), Photometry.Sample, new(2.6, 25, 30, 15))])
        {
            Surfaces = [Horizontal, Vertical]
        };

    private static async Task<JsonNode> WriteProject(LightingProject project)
    {
        using var stream = new MemoryStream();
        await JsonProjectFile.WriteAsync(stream, project);
        stream.Position = 0;
        return (await JsonNode.ParseAsync(stream))!;
    }
}
