using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class IlluminanceMapTests
{
    private static readonly CalculationGrid Grid =
        new(new(1, 2, 0.8), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), 3, 2, 3, 2);

    [Test]
    public void ScaleUsesFiniteValuesAndIncludesTheMaximumInTheLastBand()
    {
        var map = new IlluminanceMapViewModel();
        map.Show(Grid, Result(new double[,] { { 0, 9 }, { 10, double.NaN }, { 80, double.PositiveInfinity } }));
        Assert.Multiple(() =>
        {
            Assert.That(map.Maximum, Is.EqualTo(80));
            Assert.That(map.BandOf(0), Is.Zero);
            Assert.That(map.BandOf(9), Is.Zero);
            Assert.That(map.BandOf(10), Is.EqualTo(1));
            Assert.That(map.BandOf(80), Is.EqualTo(7));
        });
    }

    [Test]
    public void AZeroMapAndAnEmptyMapHaveDifferentScaleStates()
    {
        var map = new IlluminanceMapViewModel();
        map.Show(Grid, Result(new double[3, 2]));
        Assert.That(map.Maximum, Is.Zero);
        Assert.That(map.BandOf(0), Is.Zero);
        Assert.That(map.Statistics?.Uniformity, Is.Null);
        map.Show(Grid, Result(new double[,] { { double.NaN, double.PositiveInfinity }, { double.NaN, double.NaN },
            { double.NaN, double.NaN } }));
        Assert.That(map.Maximum, Is.Null);
        Assert.That(map.HasComponents, Is.False);
    }

    [Test]
    public void ReadsCellCentersAndDiscardsSelectionOnlyWhenTheResultChanges()
    {
        var map = new IlluminanceMapViewModel();
        var values = new double[,] { { 0, 9 }, { 10, double.NaN }, { 80, double.PositiveInfinity } };
        var published = Result(values);
        map.Show(Grid, published);
        var cell = new IlluminanceCell(1, 0, new(2.5, 2.5, 0.8), 10);
        Assert.Multiple(() =>
        {
            Assert.That(map.ReadAt(1.1, 0.99), Is.EqualTo(cell));
            Assert.That(map.ReadAt(1.1, 1), Is.Null);
            Assert.That(map.ReadAt(2.1, 1), Is.Null);
            Assert.That(map.ReadAt(-0.01, 0), Is.Null);
            Assert.That(map.ReadAt(3, 0), Is.Null);
            Assert.That(map.ReadAt(0, 2), Is.Null);
        });

        Assert.That(map.Select(cell), Is.True);
        map.Show(Grid, published);
        Assert.That(map.SelectedCell, Is.EqualTo(cell));
        map.Show(Grid, Result(values));
        Assert.That(map.SelectedCell, Is.Null);
        map.Select(cell);
        map.Show(null, null);
        Assert.That(map.SelectedCell, Is.Null);
    }

    [Test]
    public void AllComponentsUseTheSameSelectedCellAndTheirOwnStatistics()
    {
        var total = new double[,] { { 88, double.NaN }, { 30, double.PositiveInfinity }, { 5, double.NaN } };
        var direct = new double[,] { { 80, double.NaN }, { 10, double.NaN }, { 0, double.NaN } };
        var reflected = new double[,] { { 8, double.NaN }, { 20, double.NaN }, { 5, double.NaN } };
        var map = new IlluminanceMapViewModel();
        map.Show(Grid, new(direct, reflected, total));
        map.Select(map.ReadAt(1.5, 0.5));
        Check(map, total, 30, 5, 41, 88);
        Assert.That(map.SelectComponent(IlluminanceComponent.Direct), Is.True);
        Check(map, direct, 10, 0, 30, 80);
        Assert.That(map.SelectComponent(IlluminanceComponent.Reflected), Is.True);
        Check(map, reflected, 20, 5, 11, 20);
    }

    [Test]
    public void EmptyCurrentComponentKeepsOtherComponentsAndTheCellPositionAccessible()
    {
        var values = new double[,] { { 1e308, double.NaN }, { 1e308, double.NaN }, { double.NaN, double.NaN } };
        var empty = new double[,] { { double.PositiveInfinity, double.NaN }, { double.NaN, double.NaN }, { double.NaN, double.NaN } };
        var map = new IlluminanceMapViewModel();
        map.Show(Grid, new(values, empty, empty));
        Assert.That(map.HasComponents, Is.True);
        Assert.That(map.Statistics, Is.Null);
        Assert.That(map.SelectComponent(IlluminanceComponent.Direct), Is.True);
        Assert.That(map.Statistics?.Average, Is.EqualTo(1e308));
        Assert.That(map.Statistics?.Uniformity, Is.EqualTo(1));
        map.Select(map.ReadAt(1.5, 0.5));
        map.SelectComponent(IlluminanceComponent.Reflected);
        Assert.That(map.SelectedCell, Is.Null);
        Assert.That(map.HasComponents, Is.True);
        map.SelectComponent(IlluminanceComponent.Direct);
        Assert.That(map.SelectedCell?.Lux, Is.EqualTo(1e308));
    }

    private static void Check(IlluminanceMapViewModel map, double[,] values, double lux, double min, double average, double max)
    {
        Assert.Multiple(() =>
        {
            Assert.That(map.Values, Is.SameAs(values));
            Assert.That(map.SelectedCell, Is.EqualTo(new IlluminanceCell(1, 0, new(2.5, 2.5, 0.8), lux)));
            Assert.That(map.Statistics?.Minimum, Is.EqualTo(min));
            Assert.That(map.Statistics?.Average, Is.EqualTo(average).Within(1e-12));
            Assert.That(map.Maximum, Is.EqualTo(max));
            Assert.That(map.Statistics?.Uniformity, Is.EqualTo(min / average).Within(1e-12));
        });
    }

    private static IlluminanceResult Result(double[,] values) => new(values, values, values);
}
