using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class SurfaceReflectanceTests
{
    private static readonly RoomReflectance Coefficients = new(new(0), new(1), new(0.55));

    [TestCase(-0.01)]
    [TestCase(1.01)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void RejectsInvalidCoefficients(double value)
    {
        Assert.That(() => new DiffuseReflectance(value), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    [Test]
    public void RoomEditSurvivesOutlineChangeAndCanBeUndone()
    {
        var room = new Room(8, 6);
        var scene = new EditorScene(room, []);
        Assert.That(scene.SetRoomReflectance(Coefficients), Is.True);
        var snapshot = scene.SnapshotProject();
        Assert.That(scene.SetRoomReflectance(Coefficients), Is.False);
        Assert.That(scene.TryApplyOutline(new Room(7, 5).Vertices, 3, out _), Is.True);
        Assert.That(scene.Room.Reflectance, Is.EqualTo(Coefficients));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Room, Is.SameAs(snapshot.Room));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Room, Is.SameAs(room));
        Assert.That(scene.IsDirty, Is.False);
    }

    [Test]
    public async Task VersionEightRoundTripAndVersionSevenDefaults()
    {
        var project = CreateProject();
        var json = await WriteProject(project);
        using var current = ProjectFileTests.Json(json.ToJsonString());
        var file = new JsonProjectFile();
        var restored = await file.ReadAsync(current);
        Assert.That(restored.Room.Reflectance, Is.EqualTo(Coefficients));
        var partition = (Partition)restored.Elements[0];
        Assert.That(partition.Openings, Is.Empty);
        Assert.That(partition with { Openings = [] }, Is.EqualTo(project.Elements[0]));
        Assert.That(restored.Elements[1], Is.EqualTo(project.Elements[1]));
        Assert.That(restored.Surfaces, Is.EqualTo(project.Surfaces));

        json["formatVersion"] = 7;
        json.Remove("reflectance");
        foreach (var element in json["elements"]!.AsArray())
            element!.AsObject().Remove("reflectance");
        using var legacy = ProjectFileTests.Json(json.ToJsonString());
        restored = await file.ReadAsync(legacy);
        Assert.That(restored.Room.Reflectance, Is.EqualTo(default(RoomReflectance)));
        Assert.That(((Partition)restored.Elements[0]).Reflectance.Value, Is.Zero);
        Assert.That(((BoxObstacle)restored.Elements[1]).Reflectance.Value, Is.Zero);
        Assert.That(restored.Surfaces, Is.EqualTo(project.Surfaces));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RejectsInvalidStoredReflectance(bool element)
    {
        var json = await WriteProject(CreateProject());
        if (element)
            json["elements"]![0]!["reflectance"] = 1.01;
        else
            json["reflectance"]!["floor"] = -0.01;
        using var stream = ProjectFileTests.Json(json.ToJsonString());
        Assert.That(async () => await new JsonProjectFile().ReadAsync(stream), Throws.TypeOf<FormatException>());
    }

    [Test]
    public async Task EditorEditsRoomPartitionAndObstacleAndCanUndo()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "catalog.db"))));
            window.Show();
            try
            {
                static T Find<T>(Window owner, Func<T, bool> matches) where T : Control =>
                    owner.GetVisualDescendants().OfType<T>().Single(matches);
                static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                static void Apply(Window dialog) => Click(Find<Button>(dialog, button => Equals(button.Content, "Применить")));
                static string Format(double value) => value.ToString(CultureInfo.CurrentCulture);

                Click(Find<Button>(window, button => button.Name == "EditRoomReflectance"));
                var roomDialog = window.OwnedWindows.Single();
                var field = Find<TextBox>(roomDialog, input => input.Name == "WallsReflectance");
                field.Text = "invalid";
                Apply(roomDialog);
                Assert.That(roomDialog.IsVisible, Is.True);
                Assert.That(window.Room.Reflectance.Walls.Value, Is.Zero);
                field.Text = Format(0.55);
                Find<TextBox>(roomDialog, input => input.Name == "CeilingReflectance").Text = "1";
                Apply(roomDialog);
                Assert.That(window.Room.Reflectance, Is.EqualTo(Coefficients));

                foreach (var (candidate, value) in new (InteriorElement, double)[]
                {
                    (new Partition(new(1, 2), new(3, 2), 2), 0.4),
                    (new BoxObstacle(new(4, 3), new(5, 4), 1), 0.8)
                })
                {
                    var editing = window.EditInterior(candidate);
                    if (editing.IsFaulted)
                        await editing;
                    var dialog = window.OwnedWindows.Single();
                    Find<TextBox>(dialog, input => input.Name == "ElementReflectance").Text = Format(value);
                    Apply(dialog);
                    await editing;
                }

                var partition = (Partition)window.InteriorElements[0];
                var obstacle = (BoxObstacle)window.InteriorElements[1];
                Assert.That(partition.Reflectance.Value, Is.EqualTo(0.4));
                Assert.That(obstacle.Reflectance.Value, Is.EqualTo(0.8));

                window.SelectInterior(new(1));
                Click(Find<Button>(window, button => Equals(button.Content, "Изменить…")));
                var editDialog = window.OwnedWindows.Single();
                var reflectance = Find<TextBox>(editDialog, input => input.Name == "ElementReflectance");
                Assert.That(reflectance.Text, Is.EqualTo(Format(0.8)));
                reflectance.Text = "1";
                Apply(editDialog);
                Assert.That(((BoxObstacle)window.InteriorElements[1]).Reflectance.Value, Is.EqualTo(1));

                var undo = Find<Menu>(window, _ => true).ItemsSource!.OfType<MenuItem>()
                    .Single(item => Equals(item.Header, "Правка")).ItemsSource!.OfType<MenuItem>().Single();
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.InteriorElements[1], Is.EqualTo(obstacle));
                return true;
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                    dialog.Close();
                window.Hide();
                directory.Delete(true);
            }
        }, timeout.Token);
    }

    private static LightingProject CreateProject() => new(new Room(8, 6) { Reflectance = Coefficients }, [])
    {
        Elements =
        [
            new Partition(new(1, 2), new(3, 2), 2) { Reflectance = new(0.4) },
            new BoxObstacle(new(4, 3), new(5, 4), 1) { Reflectance = new(0.8) }
        ],
        Surfaces = [new("Стол", new(1, 1, 0.8), 2, 1, false, 0, 0.4)]
    };

    private static async Task<JsonObject> WriteProject(LightingProject project)
    {
        using var stream = new MemoryStream();
        await JsonProjectFile.WriteAsync(stream, project);
        stream.Position = 0;
        return JsonNode.Parse(stream)!.AsObject();
    }
}
