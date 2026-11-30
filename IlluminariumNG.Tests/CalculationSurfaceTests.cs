using System.Numerics;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class CalculationSurfaceTests
{
    private static readonly CalculationSurface Surface = new("Контрольная", new(1, 3, 0.8), 2, 1, false, 0, 2);
    private static readonly Photometry Constant = new([0, 180], [0], [[400, 400]]);

    [Test]
    public void GridUsesEqualIntervalsAndOrientation()
    {
        var grid = (Surface with { Step = 0.8, IsVertical = true, Azimuth = 90 }).CreateGrid();
        Assert.That(grid.Columns, Is.EqualTo(3));
        Assert.That(grid.Rows, Is.EqualTo(2));
        var center = grid.At(0.5, 0.5);
        Assert.That(center.X, Is.EqualTo(1).Within(1e-9));
        Assert.That(center.Y, Is.EqualTo(3 + 1.0 / 3).Within(1e-9));
        Assert.That(center.Z, Is.EqualTo(1.05).Within(1e-9));
        Assert.That(grid.Normal.X, Is.EqualTo(1).Within(1e-9));
        Assert.That(grid.Normal.Y, Is.EqualTo(0).Within(1e-9));
        Assert.That(grid.Normal.Z, Is.Zero);
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(double.NaN)]
    [TestCase(double.Epsilon)]
    public void RejectsInvalidStep(double step) => Assert.That((Surface with { Step = step }).Validate(), Is.Not.Null);

    [Test]
    public void ValidatesCoordinatesAndChecksCellLimit()
    {
        Assert.That((Surface with { Origin = new(double.PositiveInfinity, 0, 0) }).Validate(), Is.Not.Null);
        Assert.That((Surface with { Width = 0 }).Validate(), Is.Not.Null);
        Assert.That((Surface with { Width = CalculationSurface.MaxCells, Step = 1 }).Validate(), Is.Null);
        Assert.That((Surface with { Width = CalculationSurface.MaxCells + 1, Step = 1 }).Validate(), Is.Not.Null);
    }

    [TestCase(false, 2, 3.5f, 2.8, 100)]
    [TestCase(true, 2, 1, 1.3, 100)]
    [TestCase(true, 2, 5, 1.3, 0)]
    [TestCase(true, 2, 3, 1.3, 0)]
    public void EvaluatesLightRelativeToSurfaceNormal(bool vertical, float x, float y, double height, double expected)
    {
        var lamp = new Luminaire(new Vector2(x, y), Constant, new(height, 0, 0, 0));
        var grid = (Surface with { IsVertical = vertical }).CreateGrid();
        var result = Illuminance.Calculate(new Room(8, 6), [lamp], grid, default);
        Assert.That(result[0, 0], Is.EqualTo(expected).Within(1e-6));
    }

    [Test]
    public void ExcludesPointsOutsideRoomVolume()
    {
        var room = new Room([new(0, 0), new(4, 0), new(4, 1), new(1, 1), new(1, 4), new(0, 4)], 3);
        var grid = (Surface with { Origin = new(0, 0, 0.8), Width = 4, Length = 4, Step = 1 }).CreateGrid();
        var result = Illuminance.Calculate(room, [], grid, default);
        Assert.That(result[0, 3], Is.Zero);
        Assert.That(result[3, 0], Is.Zero);
        Assert.That(result[3, 3], Is.NaN);
        Assert.That(Illuminance.Mean(result), Is.Zero);
        var vertical = grid with { Origin = new(0, 0, 1), Along = new(0, 0, 1), Normal = new(0, -1, 0) };
        Assert.That(Illuminance.Calculate(room, [], vertical, default)[0, 3], Is.NaN);
    }
}
