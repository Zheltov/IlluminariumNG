using IlluminariumNG.Adapters.Embree;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class DiffuseReflectionTests
{
    private static readonly Photometry Isotropic = new([0, 180], [0], [[1, 1]]);

    [Test]
    public void EstimatesRadianceFromOnlyEligiblePhotonsAndTheirRadius()
    {
        var surface = new RaySurface(Guid.NewGuid());
        var hit = new RaySurfaceHit(default, new(0, 0, 1), surface);
        var map = new PhotonMap(new()
        {
            [surface] = [new(new(0.25, 0, 0), new(30, 0, 0)), new(new(0.5, 0, 0), new(70, 0, 0)),
                new(new(0.65, 0, 0), new(1000, 0, 0))],
            [surface with { Back = true }] = [new(new(0.1, 0, 0), new(1000, 0, 0))]
        }, default);

        var radiance = map.EstimateRadiance(hit, new(0.5, 0.5, 0.5), 0.6, 2, new PhotonMap.Neighbor[3]);
        Assert.That(radiance.R, Is.EqualTo(20.264236728467555).Within(1e-9));
        Assert.That(radiance.G, Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void IntegratesConstantRadianceOverTheReceivingHemisphere(bool vertical)
    {
        var normal = vertical ? new ScenePoint(-1, 0, 0) : new ScenePoint(0, 0, 1);
        var surface = new RaySurface(Guid.NewGuid());
        var intersections = new ConstantRadianceScene(normal, surface);
        var photons = new PhotonMap(new()
        {
            [surface] = [new(new(0.5, 0, 0), new(Math.PI * Math.PI / 4, 0, 0))]
        }, default);
        var reflections = new DiffuseReflections(intersections,
            new Dictionary<Guid, RgbReflectance> { [surface.MaterialSurface] = new(1, 1, 1) },
            photons, new(Neighbors: 1, MinimumNeighbors: 1));

        Assert.That(reflections.At(default, normal).Sum, Is.EqualTo(Math.PI).Within(1e-9));
        Assert.That(reflections.At(default, normal * -1).Sum, Is.Zero);
    }

    [Test]
    public void ResolvesAPathThroughThreeOpeningsOnlyAfterTwoBounces()
    {
        var room = new Room([new(0, 0), new(8, 0), new(8, 3), new(0, 3)], 3);
        static Partition Aperture(double x, double y)
        {
            return new(new(x, 0), new(x, 3), 3) { Openings = [new(y - 0.4, 0.8, 0, 3)] };
        }

        using var scene = CreateScene(room, [Aperture(2, 1.25), Aperture(4, 1.5), Aperture(6, 1.75)]);
        Luminaire[] lights = [new(new(1, 2.5f), Isotropic, new(1.5, 0, 0, 0))];
        var point = new ScenePoint(7, 0.5, 1.5);
        var grid = new CalculationGrid(point, default, default, new(-1, 0, 0), 1, 1, 1, 1);
        var settings = new PhotonMappingSettings(100_000, 50, 64, 32, 0.5, 8);
        var gray = new RgbReflectance(0.8, 0.8, 0.8);
        var red = new RgbReflectance(0.8, 0, 0);
        var green = new RgbReflectance(0, 0.8, 0);

        PhotonFlux Measure(RgbReflectance nearWall, RgbReflectance farWall)
        {
            return DiffuseReflections.Prepare(room, lights, (IRayIntersections)scene,
                new Dictionary<Guid, RgbReflectance> { [room.WallIds[0]] = nearWall, [room.WallIds[2]] = farWall },
                settings, default).At(point, grid.Normal);
        }

        Assert.That(Illuminance.Calculate(room, lights, grid, default, scene)[0, 0], Is.Zero);
        Assert.That(Measure(gray, default).Sum, Is.Zero);
        Assert.That(Measure(default, gray).Sum, Is.Zero);
        Assert.That(Measure(gray, gray).Sum, Is.InRange(1e-6, 0.01));
        Assert.That(Measure(red, green), Is.EqualTo(default(PhotonFlux)));
        var color = Measure(red, red);
        Assert.That(color.R, Is.InRange(1e-6, 0.01));
        Assert.That(color.G, Is.Zero);
        Assert.That(color.B, Is.Zero);
    }

    internal static IRayVisibility CreateScene(Room room, IReadOnlyList<InteriorElement> elements)
    {
        try
        {
            return new EmbreeVisibilityFactory().Create(room, elements);
        }
        catch (RayVisibilityException error) when (error.InnerException is DllNotFoundException &&
            Environment.GetEnvironmentVariable("ILLUMINARIUM_REQUIRE_EMBREE") != "1")
        {
            Assert.Ignore("Для интеграционных тестов нужна библиотека Embree 4.");
            throw;
        }
    }

    private sealed class ConstantRadianceScene(ScenePoint normal, RaySurface surface) : IRayIntersections
    {
        public RaySurfaceHit? Intersect(ScenePoint origin, ScenePoint direction) =>
            normal.Dot(direction) > 0 ? new(default, direction * -1, surface) : null;
    }
}
