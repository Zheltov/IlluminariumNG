using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class LuminaireEditorInputTests
{
    [TestCase(true, "", true)]
    [TestCase(false, "2", true)]
    [TestCase(false, "не число", false)]
    public void ReadsHeightOnlyInFixedMode(bool atCeiling, string height, bool valid)
    {
        Assert.That(EditorWindow.TryReadPlacement(atCeiling, height, "20", "30", "40", out var placement),
            Is.EqualTo(valid));
        if (valid)
            Assert.That(placement.Height, Is.EqualTo(atCeiling ? (double?)null : 2));
    }

    [Test]
    public void RejectsInvalidAngleInput() =>
        Assert.That(EditorWindow.TryReadPlacement(true, "", "20", "30", "не число", out _), Is.False);
    [Test]
    public void HeightDragSwitchesFromCeilingOnlyOnActualMovement()
    {
        var original = new LuminairePlacement(null, 30, 40, 50);
        Assert.That(SceneView.DragPlacement(original, LuminaireHandle.Height, 10, 2.8), Is.EqualTo(original));
        Assert.That(SceneView.DragPlacement(original, LuminaireHandle.Height, -1, 2.8).Height,
            Is.EqualTo(1.8).Within(1e-9));
        var lower = SceneView.DragPlacement(original, LuminaireHandle.Height, -10, 2.8);
        Assert.That(lower.Height, Is.GreaterThan(0).And.LessThan(2.8));
        Assert.That(lower.Validate(2.8), Is.Null);
    }

    [Test]
    public void RotationHandlesAffectOnlyTheirOwnAngleAndRespectBounds()
    {
        var original = new LuminairePlacement(2, 350, 40, 10);
        Assert.That(SceneView.DragPlacement(original, LuminaireHandle.Azimuth, 20, 2.8),
            Is.EqualTo(original with { Azimuth = 10 }));
        Assert.That(SceneView.DragPlacement(original, LuminaireHandle.Tilt, 180, 2.8),
            Is.EqualTo(original with { Tilt = 180 }));
        Assert.That(SceneView.DragPlacement(original, LuminaireHandle.Roll, -20, 2.8),
            Is.EqualTo(original with { Roll = 350 }));
        Assert.That(SceneView.DragPlacement(original, LuminaireHandle.Roll, 360, 2.8), Is.EqualTo(original));
    }
}
