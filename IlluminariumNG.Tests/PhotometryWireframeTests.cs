using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class PhotometryWireframeTests
{
    [Test]
    public void SamplesNormalizeAndCloseSeam()
    {
        var photometry = new Photometry([0, 90, 180], [0], [[100, 50, 0]]);
        var wire = PhotometryWireframe.Create(photometry);
        Assert.That(wire.Vertices[0].Z, Is.EqualTo(1).Within(0.001));
        Assert.That(wire.Vertices[9 * 36].X, Is.EqualTo(0.5).Within(0.001));
        Assert.That(wire.Edges, Does.Contain((35, 0)));
        Assert.That(wire.Vertices.All(v => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z)), Is.True);
    }

    [Test]
    public void NarrowPeakAndZeroPhotometry()
    {
        var narrow = PhotometryWireframe.Create(new Photometry([1, 5, 9], [0], [[0, 100, 0]]));
        Assert.That(narrow.Vertices[^1].X, Is.EqualTo(Math.Sin(5 * Math.PI / 180)).Within(0.000001));
        Assert.That(narrow.Vertices[^1].Z, Is.EqualTo(Math.Cos(5 * Math.PI / 180)).Within(0.000001));
        Assert.That(narrow.Edges.Any(edge => edge.A == narrow.Vertices.Count - 1), Is.True);
        var empty = PhotometryWireframe.Create(new Photometry([0, 90], [0], [[0, 0]]));
        Assert.That(empty.Vertices, Is.Empty);
        Assert.That(empty.Edges, Is.Empty);
    }

    [TestCase(1, 30, 60, 30, 60)]
    [TestCase(3, -30, 45, 60, 315)]
    [TestCase(2, 45, 0, 45, 0)]
    public void ConvertsMeasuredPeak(int type, double vertical, double horizontal, double gamma, double azimuth)
    {
        var (Gamma, Azimuth) = PhotometryWireframe.PeakAngles((PhotometricType)type, vertical, horizontal);
        Assert.That(Gamma, Is.EqualTo(gamma).Within(0.000001));
        Assert.That(Azimuth, Is.EqualTo(azimuth).Within(0.000001));
    }

    [TestCase(2)]
    [TestCase(3)]
    public void MeasuredPeakProducesNonzeroVertexForOtherPhotometricTypes(int type)
    {
        var photometry = new Photometry([0, 45, 90], [0, 45, 90],
            [[0, 0, 0], [0, 100, 0], [0, 0, 0]], (PhotometricType)type);
        var wire = PhotometryWireframe.Create(photometry);
        var vertex = wire.Vertices[^1];
        Assert.That(Math.Sqrt(vertex.Dot(vertex)), Is.EqualTo(1).Within(0.000001));
    }

    [Test]
    public void SamplesSymmetryAndOutsideMeasuredRange()
    {
        var wire = PhotometryWireframe.Create(new Photometry([0, 90], [0, 90], [[100, 100], [50, 50]]));
        Assert.That(wire.Vertices[9 * 36 + 9].Y, Is.EqualTo(0.5).Within(0.001));
        Assert.That(wire.Vertices[9 * 36 + 27].Y, Is.EqualTo(-0.5).Within(0.001));
        Assert.That(wire.Vertices[18 * 36], Is.EqualTo(default(ScenePoint)));
    }

    [Test]
    public void CacheAndWorldTransformPreserveLocalGeometry()
    {
        var cache = new PhotometryWireframeCache();
        var data = new Photometry([0, 90], [0], [[100, 100]]);
        var wire = cache.Get(data);
        Assert.That(cache.Get(data), Is.SameAs(wire));
        var origin = new ScenePoint(1, 2, 3);
        var transformed = wire.WorldVertex(9 * 36, new(null, 90, 90, 90), origin, 2);
        Assert.That(transformed.X, Is.EqualTo(3).Within(0.000001));
        Assert.That(transformed.Y, Is.EqualTo(2).Within(0.000001));
        Assert.That(transformed.Z, Is.EqualTo(3).Within(0.000001));
    }
}
