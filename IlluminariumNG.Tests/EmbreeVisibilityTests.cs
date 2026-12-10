using System.Diagnostics;
using IlluminariumNG.Adapters.Embree;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class EmbreeVisibilityTests
{
    private static readonly Room Room = new(8, 6);
    private static readonly Partition Partition = new(new(1, 3), new(7, 3), 2);
    private static readonly Partition WithDoor = Partition with { Openings = [new(2, 2, 0, 1.8)] };
    private static readonly BoxObstacle Box = new(new(3, 2), new(5, 4), 2);
    private static readonly Photometry Constant = new([0, 180], [0], [[400, 400]]);

    [Test]
    public void MeshUsesOpaquePanelsAndAllBoxFaces()
    {
        var quads = new ShadowGeometry(Room, [WithDoor, Box]).Quads().ToArray();
        Assert.That(quads.Length, Is.EqualTo(13));
        Assert.That(quads[4], Is.EqualTo(new ShadowQuad(new(1, 3, 0), new(3, 3, 0), new(3, 3, 2), new(1, 3, 2))));
        Assert.That(quads[7].A, Is.EqualTo(new ScenePoint(3, 2, 0)));
        Assert.That(quads[8].C, Is.EqualTo(new ScenePoint(5, 4, 2)));
    }

    [Test]
    public void TracesPartitionAndDoorWithOpenRayEndpoints()
    {
        using var solid = Create(Room, [Partition]);
        using var door = Create(Room, [WithDoor]);
        Assert.That(solid.IsBlocked(new(4, 2, 1), new(4, 4, 1)), Is.True); // panel diagonal
        Assert.That(door.IsBlocked(new(4, 2, 1), new(4, 4, 1)), Is.False);
        Assert.That(door.IsBlocked(new(3, 2, 1), new(3, 4, 1)), Is.True);
        Assert.That(door.IsBlocked(new(4, 2, 1.9), new(4, 4, 1.9)), Is.True);
        Assert.That(door.IsBlocked(new(4, 2, 2.1), new(4, 4, 2.1)), Is.False);
        Assert.That(solid.IsBlocked(new(4, 2, 1), new(4, 3, 1)), Is.False);
        Assert.That(solid.IsBlocked(new(4, 2, 1), new(4, 2.5, 1)), Is.False);
        Assert.That(solid.IsBlocked(new(2, 3, 1), new(4, 3, 1)), Is.True);
    }

    [Test]
    public void TracesBoxVolumeIncludingItsFaces()
    {
        using var visibility = Create(Room, [Box]);
        Assert.That(visibility.IsBlocked(new(2, 3, 1), new(6, 3, 1)), Is.True);
        Assert.That(visibility.IsBlocked(new(2, 3, 2.1), new(6, 3, 2.1)), Is.False);
        Assert.That(visibility.IsBlocked(new(2, 3, 2), new(6, 3, 2)), Is.True);
        Assert.That(visibility.IsBlocked(new(3.5, 3, 1), new(4.5, 3, 1)), Is.True);
        Assert.That(visibility.IsBlocked(new(2, 3, 1), new(3, 3, 1)), Is.False);
    }

    [Test]
    public void TracesConcaveRoomWallAndWallOpenings()
    {
        var room = new Room([new(0, 0), new(6, 0), new(6, 2), new(2, 2), new(2, 6), new(0, 6)], 3);
        using var solid = Create(room, []);
        using var open = Create(room, [new WallOpening(2, 0.5, 3, 0, 2), new WallOpening(3, 0.5, 2, 0, 2)]);
        Assert.That(solid.IsBlocked(new(1, 4, 1), new(4, 1, 1)), Is.True);
        Assert.That(open.IsBlocked(new(1, 4, 1), new(4, 1, 1)), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ClosestHitUsesConcaveShellAndIgnoresTheStartingFace(bool reverse)
    {
        RoomPoint[] outline = [new(0, 0), new(3, 0), new(6, 0), new(6, 2), new(2, 2), new(2, 6), new(0, 6)];
        var room = new Room(reverse ? outline.Reverse() : outline, 3);
        using var visibility = Create(room, []);
        var intersections = (IRayIntersections)visibility;
        var floor = intersections.Intersect(new(1, 4, 3), new(0, 0, -1));
        var ceiling = intersections.Intersect(new(4, 1, 0), new(0, 0, 1));
        var wall = intersections.Intersect(new(1, 4, 1), new(1, 0, 0));
        Assert.Multiple(() =>
        {
            Assert.That(floor?.Surface.MaterialSurface, Is.EqualTo(PhysicalSurfaces.Floor));
            Assert.That(floor?.Position.Z, Is.Zero);
            Assert.That(floor?.Normal, Is.EqualTo(new ScenePoint(0, 0, 1)));
            Assert.That(ceiling?.Surface.MaterialSurface, Is.EqualTo(PhysicalSurfaces.Ceiling));
            Assert.That(ceiling?.Position.Z, Is.EqualTo(3));
            Assert.That(ceiling?.Normal, Is.EqualTo(new ScenePoint(0, 0, -1)));
            Assert.That(wall?.Normal, Is.EqualTo(new ScenePoint(-1, 0, 0)));
            Assert.That(intersections.Intersect(new(4, 4, 1), new(0, 0, 1)), Is.Null);
            Assert.That(intersections.Intersect(new(4, 4, 1), new(-1, 0, 0)), Is.Null);
            Assert.That(visibility.IsBlocked(new(1, 4, -1), new(1, 4, 1)), Is.False);
        });
    }

    [Test]
    public void ClosestHitSeparatesPartitionSidesAndPassesThroughDoor()
    {
        using var visibility = Create(Room, [WithDoor]);
        var intersections = (IRayIntersections)visibility;
        var front = intersections.Intersect(new(2, 2, 1), new(0, 1, 0));
        var back = intersections.Intersect(new(2, 4, 1), new(0, -1, 0));
        var through = intersections.Intersect(new(4, 2, 1), new(0, 1, 0));
        Assert.Multiple(() =>
        {
            Assert.That(front?.Surface.MaterialSurface, Is.EqualTo(WithDoor.SurfaceId));
            Assert.That(back?.Surface.MaterialSurface, Is.EqualTo(WithDoor.SurfaceId));
            Assert.That(front?.Surface, Is.Not.EqualTo(back?.Surface));
            Assert.That(front?.Normal, Is.EqualTo(new ScenePoint(0, -1, 0)));
            Assert.That(back?.Normal, Is.EqualTo(new ScenePoint(0, 1, 0)));
            Assert.That(through?.Surface.MaterialSurface, Is.EqualTo(Room.WallIds[2]));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RemovesOnlyBlockedContribution(bool vertical)
    {
        var surface = new CalculationSurface("Контрольная", vertical ? new(3.5, 4, 0.5) : new(3.5, 3.7, 0.8),
            1, 1, vertical, 0, 1);
        var grid = surface.CreateGrid();
        var lamp = vertical ? new Luminaire(new(4, 2), Constant, new(1, 0, 0, 0)) :
            new Luminaire(new(4, 3), new Photometry([0, 180], [0], [[500, 500]]), new(2.4, 0, 0, 0));
        var other = new Luminaire(new(2, vertical ? 3.5f : 5.5f), Constant, new(2.5, 0, 0, 0));
        InteriorElement blocker = vertical ? Partition : Box;
        using var blocked = Create(Room, [blocker]);
        using var clear = Create(Room, vertical ? [WithDoor] : []);
        Assert.That(Illuminance.Calculate(Room, [lamp], grid, default, blocked)[0, 0], Is.Zero);
        Assert.That(Illuminance.Calculate(Room, [lamp], grid, default, clear)[0, 0], Is.EqualTo(100).Within(1e-6));
        Assert.That(Illuminance.Calculate(Room, [lamp, other], grid, default, blocked)[0, 0],
            Is.EqualTo(Illuminance.Calculate(Room, [other], grid, default, clear)[0, 0]).Within(1e-6));
    }

    [Test]
    public void NativeSceneCanBeBuiltAfterCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var factory = new EmbreeVisibilityFactory();
        cancellation.Cancel();
        Assert.That(() => factory.Create(Room, [Partition], cancellation.Token), Throws.TypeOf<OperationCanceledException>());

        using var active = new CancellationTokenSource();
        using var visibility = Create(Room, [Partition], active.Token);
        Assert.That(visibility.IsBlocked(new(4, 2, 1), new(4, 4, 1)), Is.True);
    }

    [Test]
    public void ControlSceneTiming()
    {
        var lamp = new Luminaire(new(4, 2), Constant, new(2, 0, 0, 0));
        var grid = new CalculationSurface("Эталон", new(0, 0, 0.8), 8, 6, false, 0, 0.05).CreateGrid();
        var watch = Stopwatch.StartNew();
        using var visibility = Create(Room, [WithDoor, Box]);
        var build = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        var map = Illuminance.Calculate(Room, [lamp], grid, default, visibility);
        var calculate = watch.Elapsed.TotalMilliseconds;
        Assert.That(map.Cast<double>().Count(value => value == 0), Is.GreaterThan(0));
        Assert.That(map.Cast<double>().Count(value => value > 0), Is.GreaterThan(0));
        TestContext.Out.WriteLine($"Embree: {grid.Columns} × {grid.Rows}, build {build:F2} ms, calculate {calculate:F2} ms.");
    }

    private static IRayVisibility Create(Room room, IReadOnlyList<InteriorElement> elements,
        CancellationToken cancellation = default)
    {
        try
        {
            return new EmbreeVisibilityFactory().Create(room, elements, cancellation);
        }
        catch (RayVisibilityException error) when (error.InnerException is DllNotFoundException &&
            Environment.GetEnvironmentVariable("ILLUMINARIUM_REQUIRE_EMBREE") != "1")
        {
            Assert.Ignore("Для интеграционных тестов нужна библиотека Embree 4.");
            throw;
        }
    }
}
