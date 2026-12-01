using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class IesPhotometryReaderTests
{
    internal const string PhotometricData = """
        TILT=NONE
        1 1000 1 2 1 1 2 0 0 0 1 1 10
        0 90
        0
        780 0
        """;

    [TestCase("[LUMINAIRE] Description\r\n[LUMCAT] Model\r\n[MANUFAC] Maker", "Model", "Maker")]
    [TestCase("[LUMCAT]  \n[luminaire] Description \n[MANUFAC] ", "Description", "")]
    [TestCase("[LUMCAT] \n[LUMINAIRE] ", "fallback", "")]
    public void ReadsLabelsAndFallsBackToFileName(string labels, string name, string manufacturer)
    {
        var (Name, Manufacturer, _) = IesPhotometryReader.ParseModel($"IESNA:LM-63-2002\n{labels}\n{PhotometricData}", "fallback.IES");

        Assert.That(Name, Is.EqualTo(name));
        Assert.That(Manufacturer, Is.EqualTo(manufacturer));
    }

    [Test]
    public void ReadsTypeCWithSymmetryAboutThe90To270Plane()
    {
        var distribution = ReadTable(1, "0 90", "90 180 270", "100 100 200 200 300 300");
        Assert.That(distribution.Intensity(45, 0), Is.EqualTo(200).Within(1e-9));
        Assert.That(distribution.Intensity(45, 45), Is.EqualTo(150).Within(1e-9));
        Assert.That(distribution.Intensity(45, 315), Is.EqualTo(250).Within(1e-9));
        Assert.That(distribution.Intensity(45, 270), Is.EqualTo(300).Within(1e-9));
    }

    [Test]
    public void ReadsTypeAAndPreservesTheSignOfHorizontalAngles()
    {
        var distribution = ReadTable(3, "-90 0 90", "-90 0 90", "100 200 300 400 500 600 700 800 900");
        Assert.That(distribution.Type, Is.EqualTo(PhotometricType.A));
        Assert.That(distribution.Intensity(45, 45), Is.EqualTo(300).Within(1e-9));
        Assert.That(distribution.Intensity(45, 315), Is.EqualTo(600).Within(1e-9));
        Assert.That(distribution.Intensity(45, 180), Is.Zero);
    }

    [Test]
    public void ReadsTypeBAndEvaluatesAnglesRelativeToNadir()
    {
        var distribution = ReadTable(2, "-90 0 90", "-90 0 90", "100 200 300 400 500 600 700 800 900");
        Assert.That(distribution.Type, Is.EqualTo(PhotometricType.B));
        Assert.That(distribution.Intensity(0, 0), Is.EqualTo(500).Within(1e-9));
        Assert.That(distribution.Intensity(45, 0), Is.EqualTo(550).Within(1e-9));
        Assert.That(distribution.Intensity(45, 90), Is.EqualTo(350).Within(1e-9));
        Assert.That(distribution.Intensity(45, 270), Is.EqualTo(650).Within(1e-9));
    }

    [TestCase(2)]
    [TestCase(3)]
    public void FoldsLaterallySymmetricTables(int type)
    {
        var distribution = ReadTable(type, "-90 0 90", "0 90", "100 200 300 400 500 600");
        Assert.That(distribution.Intensity(45, 45), Is.GreaterThan(0));
        Assert.That(distribution.Intensity(45, 45), Is.EqualTo(distribution.Intensity(45, 315)).Within(1e-9));
    }

    internal static Photometry ReadTable(int type, string vertical, string horizontal, string candela) =>
        IesPhotometryReader.Parse($"""
            TILT=NONE
            1 1000 1 {vertical.Split(' ').Length} {horizontal.Split(' ').Length} {type} 2 0 0 0 1 1 10
            {vertical}
            {horizontal}
            {candela}
            """);

    [TestCase("TILT=INCLUDE")]
    [TestCase("TILT=NONE\n1 1000 1 2 1 2 2 0 0 0 1 1 10\n0 90\n0\n780 0")]
    public void RejectsUnsupportedPhotometryEvenWhenMetadataIsValid(string content)
    {
        Assert.Throws<FormatException>(() => IesPhotometryReader.ParseModel($"[LUMCAT] Model\n{content}", "a.ies"));
    }
}
