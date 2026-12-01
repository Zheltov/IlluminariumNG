using System.Numerics;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class IlluminanceTests
{
    private static readonly Luminaire Lamp = new(new Vector2(2, 2), Photometry.Sample);

    [Test]
    public void RectangleMatchesLegacyFormulaAtEveryCell()
    {
        var map = Illuminance.Calculate(new Room(8, 6), [Lamp], default);
        for (var x = 0; x < Illuminance.Columns; x++)
        {
            for (var y = 0; y < Illuminance.Rows; y++)
            {
                var dx = (x + 0.5) * 8 / Illuminance.Columns - 2;
                var dy = (y + 0.5) * 6 / Illuminance.Rows - 2;
                var distance = Math.Sqrt(dx * dx + dy * dy + 4);
                var cosine = 2 / distance;
                var intensity = Lamp.Distribution.Intensity(Math.Acos(cosine) * 180 / Math.PI, 0);
                var expected = intensity * cosine / (distance * distance);
                Assert.That(map[x, y], Is.EqualTo(expected).Within(Math.Max(1e-9, 1e-9 * expected)), $"Cell ({x}, {y})");
            }
        }
    }

    [Test]
    public void HigherCeilingChangesIlluminanceBelowLamp()
    {
        var low = new Room(8, 6);
        var high = new Room(low.Vertices, 4);
        Assert.That(Illuminance.Calculate(high, [Lamp], default)[8, 8],
            Is.LessThan(Illuminance.Calculate(low, [Lamp], default)[8, 8]));
    }

    [TestCase(1.8, 780)]
    [TestCase(2.8, 195)]
    [TestCase(0.8, 0)]
    [TestCase(0.5, 0)]
    public void UsesActualHeightOnTheUpperSideOfTheWorkPlane(double height, double expected)
    {
        var light = Lamp with { Position = new Vector2(0.125f, 0.125f), Placement = new(height, 0, 0, 0) };
        Assert.That(Illuminance.Calculate(new Room(8, 6), [light], default)[0, 0],
            Is.EqualTo(expected).Within(1e-9));
    }

    [Test]
    public void CombinedRotationKeepsTheAxisAndRotatesTheLocalTransverseDirection()
    {
        var aiming = new LuminaireRotation(new(null, 90, 60, 0));
        var rolled = new LuminaireRotation(new(null, 90, 60, 90));
        Assert.That(rolled.Axis, Is.EqualTo(aiming.Axis));
        Assert.That(rolled.Axis.X, Is.EqualTo(0).Within(1e-12));
        Assert.That(rolled.Axis.Y, Is.EqualTo(Math.Sqrt(3) / 2).Within(1e-12));
        Assert.That(rolled.Axis.Z, Is.EqualTo(-0.5).Within(1e-12));
        Assert.That(rolled.Across.X, Is.EqualTo(1).Within(1e-12));
        Assert.That(rolled.Across.Y, Is.EqualTo(0).Within(1e-12));
        Assert.That(rolled.Across.Z, Is.EqualTo(0).Within(1e-12));
        var (gamma, azimuth) = rolled.LocalAngles(1, 0, -1, Math.Sqrt(2));
        Assert.That(gamma, Is.EqualTo(Math.Acos(0.5 / Math.Sqrt(2)) * 180 / Math.PI).Within(1e-9));
        Assert.That(azimuth, Is.EqualTo(360 - Math.Atan(Math.Sqrt(3) / 2) * 180 / Math.PI).Within(1e-9));
    }

    [TestCase(1, "0 90", "0 90 180 270 360", "100 100 300 300 0 0 500 500 100 100", 500)]
    [TestCase(2, "-90 0 90", "-90 0 90", "100 100 100 200 200 200 500 500 500", 350)]
    [TestCase(3, "-90 0 90", "-90 0 90", "100 100 100 200 200 200 500 500 500", 500)]
    public void AzimuthRotatesAsymmetricPhotometry(int type, string vertical, string horizontal, string candela, int expected)
    {
        var distribution = IesPhotometryReaderTests.ReadTable(type, vertical, horizontal, candela);
        var light = new Luminaire(new Vector2(0.125f, 0.125f), distribution, new(1.8, 90, 0, 0));
        var map = Illuminance.Calculate(new Room(8, 6), [light], default);
        Assert.That(map[4, 0], Is.EqualTo(expected / (2 * Math.Sqrt(2))).Within(1e-9));
    }

    [Test]
    public void RollRotatesTheAsymmetricBeamAboutItsOpticalAxis()
    {
        var distribution = IesPhotometryReaderTests.ReadTable(1, "0 90", "0 90 180 270 360",
            "100 100 300 300 100 100 500 500 100 100");
        var light = new Luminaire(new Vector2(0.125f, 0.125f), distribution, new(1.8, 0, 0, 0));
        var room = new Room(8, 6);
        var before = Illuminance.Calculate(room, [light], default);
        var after = Illuminance.Calculate(room, [light with { Placement = light.Placement with { Roll = 90 } }], default);
        Assert.That(after[0, 0], Is.EqualTo(before[0, 0]).Within(1e-9));
        Assert.That(before[4, 0], Is.EqualTo(100 / (2 * Math.Sqrt(2))).Within(1e-9));
        Assert.That(after[4, 0], Is.EqualTo(300 / (2 * Math.Sqrt(2))).Within(1e-9));
    }

    [Test]
    public void ConcaveMapMasksExteriorCells()
    {
        var map = Illuminance.Calculate(new Room(RoomTests.Concave(), 3.4), [Lamp], default);
        Assert.That(map[16, 12], Is.NaN);
        Assert.That(double.IsFinite(map[2, 12]), Is.True);
    }

    [Test]
    public void MeanIgnoresMaskedCells() =>
        Assert.That(Illuminance.Mean(new double[,] { { 10, double.NaN }, { 20, double.NaN } }), Is.EqualTo(15).Within(1e-9));

    [Test]
    public void CancellationStopsCalculation() =>
        Assert.Throws<OperationCanceledException>(() =>
            Illuminance.Calculate(new Room(8, 6), [Lamp], new CancellationToken(true)));
}
