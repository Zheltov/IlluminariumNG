using System.Numerics;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class LuminairePlacementTests
{
    private static EditorScene Scene() => new(new Room(8, 6),
        [new(new(2, 2), Photometry.Sample), new(new(4, 4), Photometry.Sample)]);

    [Test]
    public void PropertiesAreValidatedAndCommittedAtomically()
    {
        var scene = Scene();
        var original = scene.Lights.ToArray();
        var result = new double[1, 1];
        scene.TryPublishResult(scene.Revision, result);
        Assert.That(scene.TrySetLightProperties(0, new(3, 3), new(0, 0, 0, 0), out var error), Is.False);
        Assert.That(error, Is.Not.Null);
        Assert.That(scene.TrySetLightProperties(0, new(-1, 3), new(2, 20, 30, 40), out error), Is.False);
        Assert.That(error, Is.Not.Null);
        Assert.That(scene.TrySetLightProperties(0, new(float.NaN, 3), default, out _), Is.False);
        Assert.That(scene.Lights, Is.EqualTo(original));
        Assert.That(scene.CanUndo, Is.False);
        Assert.That(scene.Result, Is.SameAs(result));
        Assert.That(scene.TrySetLightProperties(0, original[0].Position, original[0].Placement, out error), Is.False);
        Assert.That(error, Is.Null);
        Assert.That(scene.TrySetLightProperties(0, new(0, 3.123f), new(2, 20, 30, 40), out _), Is.True);
        Assert.That(scene.Lights[0].Position.X, Is.EqualTo(0));
        Assert.That(scene.Lights[0].Position.Y, Is.EqualTo(3.123).Within(0.000001));
        Assert.That(scene.Lights[1], Is.EqualTo(original[1]));
        Assert.That(scene.Result, Is.Null);
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Lights, Is.EqualTo(original));
        Assert.That(scene.CanUndo, Is.False);
    }

    [Test]
    public void EditsOneInstanceAndPreservesPlacementWhenMoving()
    {
        var scene = Scene();
        Assert.That(scene.Lights[0].Placement.HeightIn(scene.Room), Is.EqualTo(scene.Room.Height));
        Assert.That(scene.TrySetLightPlacement(0, new(2.4, -30, 30, 725), out _), Is.True);
        var placement = new LuminairePlacement(2.4, 330, 30, 5);
        Assert.That(scene.Lights[0].Placement, Is.EqualTo(placement));
        Assert.That(scene.Lights[1].Placement, Is.EqualTo(default(LuminairePlacement)));
        Assert.That(scene.TryMoveLight(0, new Vector2(3, 2)), Is.True);
        Assert.That(scene.Lights[0].Placement, Is.EqualTo(placement));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Lights[0].Placement, Is.EqualTo(placement));
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.Lights[0].Placement, Is.EqualTo(default(LuminairePlacement)));
    }

    [TestCase(0, 0, 0, 0)]
    [TestCase(3, 0, 0, 0)]
    [TestCase(double.NaN, 0, 0, 0)]
    [TestCase(2, double.PositiveInfinity, 0, 0)]
    [TestCase(2, 0, -1, 0)]
    [TestCase(2, 0, 181, 0)]
    [TestCase(2, 0, 0, double.NaN)]
    public void RejectsInvalidPlacementWithoutChangingHistory(double height, double azimuth, double tilt, double roll)
    {
        var scene = Scene();
        var result = new double[1, 1];
        scene.TryPublishResult(scene.Revision, result);
        Assert.That(scene.TrySetLightPlacement(0, new(height, azimuth, tilt, roll), out var error), Is.False);
        Assert.That(error, Is.Not.Null);
        Assert.That(scene.CanUndo, Is.False);
        Assert.That(scene.Revision, Is.Zero);
        Assert.That(scene.Result, Is.SameAs(result));
    }

    [Test]
    public void PlacementInvalidatesCalculationAndProtectsFixedHeightFromCeilingChanges()
    {
        var scene = Scene();
        var revision = scene.Revision;
        scene.TryPublishResult(revision, new double[1, 1]);
        Assert.That(scene.TrySetLightPlacement(0, new(scene.Room.Height, 0, 180, 0), out _), Is.True);
        Assert.That(scene.Result, Is.Null);
        Assert.That(scene.TryPublishResult(revision, new double[1, 1]), Is.False);
        Assert.That(scene.TryApplyOutline(scene.Room.Vertices, 2.7, out var error), Is.False);
        Assert.That(error, Does.Contain("ниже светильника"));
        Assert.That(scene.TrySetLightPlacement(0, scene.Lights[0].Placement, out error), Is.False);
        Assert.That(error, Is.Null);
        Assert.That(scene.TryUndo(), Is.True);
        Assert.That(scene.CanUndo, Is.False);
        Assert.That(scene.TryApplyOutline(scene.Room.Vertices, 2.7, out _), Is.True);
        Assert.That(scene.Lights[0].Placement.HeightIn(scene.Room), Is.EqualTo(2.7));
    }
}
