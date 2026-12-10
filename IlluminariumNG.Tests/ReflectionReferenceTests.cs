using System.Diagnostics;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class ReflectionReferenceTests
{
    private static readonly Photometry Isotropic = new([0, 180], [0], [[1, 1]]);
    private static readonly ScenePoint Down = new(0, 0, -1);
    private static readonly PhotonMappingSettings ReferenceQuality = new(160_000, 100, 32, 16);

    [TestCase(0.25, 0.25, false, new double[] { 0.2218, 0.1836, 0.1154, 0.0653, 0.0370, 0.0217 })]
    [TestCase(0.50, 0.50, false, new double[] { 0.5281, 0.4461, 0.2957, 0.1798, 0.1094, 0.0685 })]
    [TestCase(0.75, 0.75, false, new double[] { 1.0260, 0.8912, 0.6362, 0.4269, 0.2879, 0.1987 })]
    [TestCase(0.90, 0.90, false, new double[] { 1.6176, 1.4437, 1.1061, 0.8141, 0.6055, 0.4599 })]
    [TestCase(0.25, 0.75, false, new double[] { 0.2832, 0.2403, 0.1609, 0.0985, 0.0600, 0.0374 })]
    [TestCase(0.75, 0.25, false, new double[] { 0.6955, 0.5796, 0.3711, 0.2163, 0.1266, 0.0768 })]
    [TestCase(0.50, 0.50, true, new double[] { 0.5281, 0.4461, 0.2957, 0.1798, 0.1094, 0.0685 })]
    [TestCase(0.25, 0.75, true, new double[] { 0.2832, 0.2403, 0.1609, 0.0985, 0.0600, 0.0374 })]
    public void SobolevReflectedIlluminance(double lower, double upper, bool photometric, double[] expected) =>
        VerifySobolev(lower, upper, expected, 0.13, ReferenceQuality, photometric: photometric);

    [TestCase(0.75, 0.25, new double[] { 0.6955, 0.5796, 0.3711, 0.2163, 0.1266, 0.0768 })]
    [TestCase(0.25, 0.75, new double[] { 0.2832, 0.2403, 0.1609, 0.0985, 0.0600, 0.0374 })]
    [TestCase(0.75, 0.75, new double[] { 1.0260, 0.8912, 0.6362, 0.4269, 0.2879, 0.1987 })]
    public void SobolevDiffuseLuminance(double lower, double upper, double[] expected) =>
        VerifySobolev(lower, upper, expected, 0.20, ReferenceQuality, receiverReflectance: lower);

    [TestCase(1.0)]
    [TestCase(0.975)]
    public void SobolevMeasurementPlane(double height) =>
        VerifySobolev(0.5, 0.5, [0.5281, 0.4461, 0.2957, 0.1798, 0.1094, 0.0685],
            0.4, ReferenceQuality, height: height);

    [TestCase(3, 0.5, 1, 0.20, new double[] { 45, 46, 45, 43, 39 })]
    [TestCase(0, 0.5, 1, 0.25, new double[] { 19, 20, 20, 18, 18 })]
    [TestCase(0, 0.5, 2, 0.40, new double[] { 40, 37, 40, 37 })]
    [TestCase(0, 0.0, 1, 0.00, new double[] { 0, 0, 0, 0, 0 })]
    public void Room5ReflectedIlluminance(double height, double reflectance, int lightCount, double tolerance, double[] expected)
    {
        var room = RectangularRoom(5, 3);
        using var scene = DiffuseReflectionTests.CreateScene(room, []);
        var reflections = DiffuseReflections.Prepare(room, Room5Lights(lightCount), (IRayIntersections)scene,
            UniformMaterials(room, reflectance), ReferenceQuality, default);

        // The point photometry integrates to 3066.84 lm with linear interpolation.
        const double fluxRatio = 3066.84 / 3080;
        var normal = height == 0 ? new ScenePoint(0, 0, 1) : Down;
        AssertSeries([.. expected.Select(lux => lux * fluxRatio)],
            x => reflections.At(new(x, 0, height), normal).Sum, tolerance);
    }

    [TestCase(0.1)]
    [TestCase(0.2)]
    [TestCase(0.3)]
    [TestCase(0.4)]
    [TestCase(0.5)]
    [TestCase(0.6)]
    [TestCase(0.7)]
    [TestCase(0.8)]
    [TestCase(0.9)]
    public void PhotometricCubeSatisfiesTheTotalFluxBalance(double reflectance)
    {
        var room = RectangularRoom(1, 1);
        using var scene = DiffuseReflectionTests.CreateScene(room, []);
        var reflections = DiffuseReflections.Prepare(room, [Lamp(0, 0.5, Isotropic)], (IRayIntersections)scene,
            UniformMaterials(room, reflectance), new(100_000, 80, 24, 12), default);

        var total = 0d;
        const int cells = 8;
        for (var x = 0; x < cells; x++)
        {
            for (var y = 0; y < cells; y++)
            {
                var u = (x + 0.5) / cells;
                var v = (y + 0.5) / cells;
                total += reflections.At(new(u - 0.5, v - 0.5, 0), new(0, 0, 1)).Sum;
                total += reflections.At(new(u - 0.5, v - 0.5, 1), Down).Sum;
                total += reflections.At(new(-0.5, u - 0.5, v), new(1, 0, 0)).Sum;
                total += reflections.At(new(0.5, u - 0.5, v), new(-1, 0, 0)).Sum;
                total += reflections.At(new(u - 0.5, -0.5, v), new(0, 1, 0)).Sum;
                total += reflections.At(new(u - 0.5, 0.5, v), new(0, -1, 0)).Sum;
            }
        }

        var expected = 4 * Math.PI / 6 * reflectance / (1 - reflectance);
        Assert.That(total / (6 * cells * cells), Is.EqualTo(expected).Within(0.10 * expected));
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    [Explicit("Замер длительности расчёта")]
    public void MeasureReflectionQuality(bool cube, bool accurate)
    {
        var room = cube ? RectangularRoom(1, 1) : RectangularRoom(5, 3);
        var lights = cube ? [Lamp(0, 0.5, Isotropic)] : Room5Lights(1);
        var grid = CalculationGrid.WorkPlane(room) with
        {
            Origin = new(room.MinX, room.MinY, cube ? 0.25 : Room.WorkHeight),
            Columns = cube ? 32 : 80,
            Rows = cube ? 24 : 60
        };
        var quality = accurate ? ReflectionQuality.Accurate : ReflectionQuality.Fast;
        var settings = PhotonMappingSettings.For(quality);
        var materials = UniformMaterials(room, 0.5);
        var prepTimes = new double[3];
        var gridTimes = new double[3];
        var totalTimes = new double[3];
        for (var i = -1; i < prepTimes.Length; i++)
        {
            var watch = Stopwatch.StartNew();
            using var scene = DiffuseReflectionTests.CreateScene(room, []);
            var reflections = DiffuseReflections.Prepare(room, lights, (IRayIntersections)scene, materials, settings, default);
            var prepared = watch.Elapsed.TotalMilliseconds;
            var result = Illuminance.CalculateWithReflections(room, lights, grid, scene, null, reflections, default);
            var finished = watch.Elapsed.TotalMilliseconds;
            Assert.That(result.Reflected[grid.Columns / 2, grid.Rows / 2], Is.GreaterThan(0));
            if (i < 0)
                continue;

            prepTimes[i] = prepared;
            gridTimes[i] = finished - prepared;
            totalTimes[i] = finished;
        }

        Array.Sort(prepTimes);
        Array.Sort(gridTimes);
        Array.Sort(totalTimes);
        TestContext.Out.WriteLine($"{(cube ? "Cube" : "Room5")} {quality}, {grid.Columns}x{grid.Rows}: " +
            $"prepare {prepTimes[1]:F1} ms, grid {gridTimes[1]:F1} ms, total {totalTimes[1]:F1} ms");
    }

    internal static void VerifySobolev(double lower, double upper, double[] expected, double tolerance,
        PhotonMappingSettings settings, bool photometric = false, double height = 1, double? receiverReflectance = null)
    {
        var room = RectangularRoom(100, 1);
        using var scene = DiffuseReflectionTests.CreateScene(room, []);
        var distribution = photometric ? new Photometry([0, 90, 180], [0], [[1, 1, 1]]) : Isotropic;
        var reflections = DiffuseReflections.Prepare(room, [Lamp(0, 0.5, distribution)], (IRayIntersections)scene,
            new Dictionary<Guid, RgbReflectance>
            {
                [PhysicalSurfaces.Floor] = new(lower, lower, lower),
                [PhysicalSurfaces.Ceiling] = new(upper, upper, upper)
            }, settings, default);

        var lambertian = receiverReflectance is { } reflectance ? reflectance / Math.PI : 1;
        AssertSeries([.. expected.Select(value => value * lambertian)],
            x => reflections.At(new(x, 0, height), Down).Sum * lambertian, tolerance);
    }

    private static void AssertSeries(double[] expected, Func<double, double> read, double tolerance)
    {
        Assert.Multiple(() =>
        {
            for (var i = 0; i < expected.Length; i++)
            {
                var x = i * 0.5;
                Assert.That(read(x), Is.EqualTo(expected[i]).Within(expected[i] * tolerance), $"x = {x} m");
            }
        });
    }

    private static Room RectangularRoom(double size, double height)
    {
        var edge = size / 2;
        return new([new(-edge, -edge), new(edge, -edge), new(edge, edge), new(-edge, edge)], height);
    }

    private static Luminaire Lamp(float x, double height, Photometry distribution) => new(new(x, 0), distribution, new(height, 0, 0, 0));

    private static Luminaire[] Room5Lights(int lightCount)
    {
        double[] candela = [837.5, 815.8, 759.3, 683.8, 604.8, 530.3, 456.5, 366.9, 263, 170,
            104.9, 66.9, 44.9, 32.3, 24.4, 18.3, 12.8, 7.4, 2.2, 0];
        var photometry = new Photometry([.. Enumerable.Range(0, candela.Length).Select(i => i * 5d)], [0],
            [[.. candela.Select(i => i * 3.08)]]);
        return lightCount == 1 ? [Lamp(0, 2.5, photometry)] :
            [Lamp(-1.5f, 2.5, photometry), Lamp(1.5f, 2.5, photometry)];
    }

    private static Dictionary<Guid, RgbReflectance> UniformMaterials(Room room, double reflectance) =>
        PhysicalSurfaces.Ids(room, []).ToDictionary(id => id, _ => new RgbReflectance(reflectance, reflectance, reflectance));
}
