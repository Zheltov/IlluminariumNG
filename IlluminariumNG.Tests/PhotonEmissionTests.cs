using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class PhotonEmissionTests
{
    [Test]
    public void SamplesZenithBandsInProportionToTheirCandela()
    {
        var emission = new PhotonEmission(new([0, 45, 90], [0], [[1, 2, 3]]));
        var random = new Random(127);
        var horizontal = 0;
        var vertical = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var direction = emission.Sample(random);
            if (direction.Z < 0.25)
                horizontal++;
            if (direction.Z > 0.75)
                vertical++;
        }

        Assert.That((double)horizontal / vertical, Is.EqualTo(1.7661322).Within(0.10));
    }

    [Test]
    public void SamplesAsymmetricAzimuthAndPreservesTheScale()
    {
        var emission = new PhotonEmission(new([0, 180], [0, 90, 180, 270, 360],
            [[3, 3], [2, 2], [1, 1], [2, 2], [3, 3]]));
        var random = new Random(143);
        var positive = Enumerable.Range(0, 20_000).Count(_ => emission.Sample(random).X > 0);
        Assert.That(positive / 20_000.0, Is.EqualTo(0.625).Within(0.02));
        Assert.That(emission.Flux, Is.EqualTo(8 * Math.PI).Within(1e-9));
    }

    [Test]
    public void PreservesNarrowBeamFluxAndUsesTheLuminaireRotation()
    {
        var room = new Room(4, 3);
        var photometry = new Photometry([0, 1], [0], [[100, 100]]);
        var lights = new PhotonSources(room, [new(new(2, 1), photometry, new(1.5, 90, 90, 0))], default);
        var random = new Random(17);
        Assert.That(lights.Flux, Is.EqualTo(0.095695955557466).Within(1e-9));
        for (var i = 0; i < 256; i++)
        {
            var (origin, direction) = lights.Sample(random);
            Assert.That(origin, Is.EqualTo(new ScenePoint(2, 1, 1.5)));
            Assert.That(direction.Y, Is.GreaterThanOrEqualTo(Math.Cos(Math.PI / 180)));
        }
    }

    [Test]
    public void PreservesTheAngularSupportOfTypesAAndB()
    {
        var typeA = new PhotonEmission(new([0, 1, 90], [0, 90], [[100, 0, 0], [100, 0, 0]], PhotometricType.A));
        var typeB = new PhotonEmission(new([0, 1, 90], [0, 1, 90],
            [[100, 0, 0], [0, 0, 0], [0, 0, 0]], PhotometricType.B));
        const double beamAngle = Math.PI / 180;
        var expectedA = 100 * Math.PI * (1 - Math.Cos(beamAngle)) / beamAngle;
        var expectedB = 100 * beamAngle * beamAngle;
        Assert.That(typeA.Flux, Is.EqualTo(expectedA).Within(expectedA * 0.01));
        // The unit Jacobian at the optical axis approximates this one-degree Type B beam.
        Assert.That(typeB.Flux, Is.EqualTo(expectedB).Within(expectedB * 0.03));
    }

    [Test]
    public void SelectsSourcesByFluxAndSkipsZeroFlux()
    {
        var room = new Room(4, 3);
        var dim = new Luminaire(new(1, 1), new([0, 180], [0], [[1, 1]]));
        var bright = new Luminaire(new(2, 1), new([0, 180], [0], [[3, 3]]));
        var dark = new Luminaire(new(3, 1), new([0, 180], [0], [[0, 0]]));
        var sources = new PhotonSources(room, [dim, bright, dark], default);
        var random = new Random(397);
        var counts = new int[4];
        for (var i = 0; i < 20_000; i++)
            counts[(int)sources.Sample(random).Origin.X]++;

        Assert.That(sources.Flux, Is.EqualTo(16 * Math.PI).Within(1e-9));
        Assert.That(counts[1] / 20_000.0, Is.EqualTo(0.25).Within(0.02));
        Assert.That(counts[3], Is.Zero);
        Assert.That(new PhotonSources(room, [dark], default).Flux, Is.Zero);
    }
}
