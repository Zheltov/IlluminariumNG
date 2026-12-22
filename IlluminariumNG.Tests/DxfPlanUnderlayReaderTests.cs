using System.Text;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class DxfPlanUnderlayReaderTests
{
    private static MemoryStream Dxf(string entities, string blocks = "") => new(Encoding.ASCII.GetBytes(
        "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1015\n9\n$INSUNITS\n70\n4\n0\nENDSEC\n" +
        "0\nSECTION\n2\nBLOCKS\n" + blocks + "0\nENDSEC\n" +
        "0\nSECTION\n2\nENTITIES\n" + entities + "0\nENDSEC\n0\nEOF\n"));

    private const string Line = "0\nLINE\n100\nAcDbEntity\n8\n0\n100\nAcDbLine\n10\n0\n20\n0\n30\n0\n11\n1\n21\n0\n31\n0\n";

    [TestCase(0)]
    [TestCase(1)]
    public async Task UnknownOrUnsupportedUnitsRequireSelection(int code)
    {
        using var original = Dxf(Line);
        var text = Encoding.ASCII.GetString(original.ToArray()).Replace("$INSUNITS\n70\n4", $"$INSUNITS\n70\n{code}");
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes(text));
        var result = await new DxfPlanUnderlayReader().ReadAsync(stream);
        Assert.That(result.SuggestedUnits, Is.Null);
        Assert.That(result.Primitives, Has.Length.EqualTo(1));
    }

    [TestCase(-1, false)]
    [TestCase(0, false)]
    [TestCase(1, true)]
    public async Task FileSizeLimitAcceptsBoundaryAndRejectsAbove(int extra, bool rejected)
    {
        using var stream = Dxf(Line);
        var limit = checked((int)stream.Length - extra);
        var reader = new DxfPlanUnderlayReader(maxFileBytes: limit);
        if (rejected)
            Assert.That(Assert.ThrowsAsync<FormatException>(async () => await reader.ReadAsync(stream))!.Message, Does.Contain("50 МиБ"));
        else
            Assert.That((await reader.ReadAsync(stream)).Primitives, Has.Length.EqualTo(1));
    }

    [TestCase(-1, false)]
    [TestCase(0, false)]
    [TestCase(1, true)]
    public async Task ProductionFileSizeLimitIsInclusive(int extra, bool rejected)
    {
        using var source = Dxf(Line);
        using var stream = new MemoryStream();
        source.CopyTo(stream);
        stream.SetLength(DxfPlanUnderlayReader.MaxFileBytes + extra);
        stream.Position = 0;
        var reader = new DxfPlanUnderlayReader();
        if (rejected)
            Assert.That(Assert.ThrowsAsync<FormatException>(async () => await reader.ReadAsync(stream))!.Message, Does.Contain("50 МиБ"));
        else
            Assert.That((await reader.ReadAsync(stream)).Primitives, Has.Length.EqualTo(1));
    }

    [TestCase(2, false)]
    [TestCase(3, false)]
    [TestCase(4, true)]
    public async Task PrimitiveLimitAcceptsBoundaryAndRejectsAbove(int count, bool rejected)
    {
        using var stream = Dxf(string.Concat(Enumerable.Repeat(Line, count)));
        var reader = new DxfPlanUnderlayReader(maxPrimitives: 3);
        if (rejected)
            Assert.That(Assert.ThrowsAsync<FormatException>(async () => await reader.ReadAsync(stream))!.Message, Does.Contain("предел"));
        else
            Assert.That((await reader.ReadAsync(stream)).Primitives, Has.Length.EqualTo(count));
    }

    [Test]
    public async Task SkipsInvisibleEntitiesAndWarnsAboutUnsupportedObjects()
    {
        var hidden = Line.Replace("100\nAcDbLine", "60\n1\n100\nAcDbLine");
        var circle = "0\nCIRCLE\n100\nAcDbEntity\n8\n0\n100\nAcDbCircle\n10\n0\n20\n0\n30\n0\n40\n1\n";
        var result = await new DxfPlanUnderlayReader().ReadAsync(Dxf(Line + hidden + circle));
        Assert.That(result.Primitives, Has.Length.EqualTo(1));
        Assert.That(result.Warnings, Has.Some.Contains("CIRCLE"));
    }

    [Test]
    public void RejectsEmptyAndDamagedDrawings()
    {
        Assert.ThrowsAsync<FormatException>(async () => await new DxfPlanUnderlayReader().ReadAsync(Dxf("")));
        Assert.ThrowsAsync<FormatException>(async () => await new DxfPlanUnderlayReader().ReadAsync(new MemoryStream([1, 2, 3])));
    }

    private static string Insert(string name) =>
        $"0\nINSERT\n100\nAcDbEntity\n8\n0\n100\nAcDbBlockReference\n2\n{name}\n10\n0\n20\n0\n";

    private static string Block(string name, string contents) =>
        $"0\nBLOCK\n100\nAcDbEntity\n8\n0\n100\nAcDbBlockBegin\n2\n{name}\n70\n0\n10\n0\n20\n0\n30\n0\n" +
        contents + "0\nENDBLK\n";

    [TestCase(1, false)]
    [TestCase(2, false)]
    [TestCase(3, true)]
    public async Task DepthLimitAcceptsBoundaryAndRejectsAbove(int depth, bool rejected)
    {
        var blocks = string.Concat(Enumerable.Range(0, depth).Select(i => Block($"B{i}",
            i + 1 < depth ? Insert($"B{i + 1}") : Line)));
        using var stream = Dxf(Insert("B0"), blocks);
        var reader = new DxfPlanUnderlayReader(maxDepth: 2);
        if (rejected)
            Assert.That(Assert.ThrowsAsync<FormatException>(async () => await reader.ReadAsync(stream))!.Message, Does.Contain("глубина").IgnoreCase);
        else
            Assert.That((await reader.ReadAsync(stream)).Primitives, Has.Length.EqualTo(1));
    }

    [Test]
    public async Task RecursiveBlockIsReportedAndDoesNotSuppressOtherGeometry()
    {
        using var stream = Dxf(Insert("B"), Block("B", Line + Insert("B")));
        var drawing = await new DxfPlanUnderlayReader().ReadAsync(stream);
        Assert.That(drawing.Primitives, Has.Length.EqualTo(1));
        Assert.That(drawing.Warnings, Has.Some.Contains("циклическая"));
    }

    [Test]
    public async Task ExternalReferenceIsReportedAndNotExpanded()
    {
        var block = Block("EXTERNAL", Line).Replace("70\n0\n10", "70\n4\n1\nmissing.dwg\n10");
        using var stream = Dxf(Line + Insert("EXTERNAL"), block);
        var drawing = await new DxfPlanUnderlayReader().ReadAsync(stream);
        Assert.That(drawing.Primitives, Has.Length.EqualTo(1));
        Assert.That(drawing.Warnings, Has.Some.Contains("внешняя"));
    }

    [Test]
    public async Task TableEntityIsReportedRatherThanExpandedAsARegularBlock()
    {
        var table = "0\nACAD_TABLE\n100\nAcDbEntity\n8\n0\n100\nAcDbBlockReference\n2\nB\n10\n0\n20\n0\n30\n0\n100\nAcDbTable\n";
        using var stream = Dxf(Line + table, Block("B", Line));
        var drawing = await new DxfPlanUnderlayReader().ReadAsync(stream);
        Assert.That(drawing.Primitives, Has.Length.EqualTo(1));
        Assert.That(drawing.Warnings, Has.Some.Contains("ACAD_TABLE"));
    }

    [Test]
    public async Task ReadsLineInScaledRotatedBlock()
    {
        var block = "0\nBLOCK\n100\nAcDbEntity\n8\n0\n100\nAcDbBlockBegin\n2\nB\n70\n0\n10\n0\n20\n0\n30\n0\n" +
            "0\nLINE\n100\nAcDbEntity\n8\n0\n100\nAcDbLine\n10\n0\n20\n0\n30\n0\n11\n1000\n21\n0\n31\n0\n0\nENDBLK\n";
        var insert = "0\nINSERT\n100\nAcDbEntity\n8\n0\n100\nAcDbBlockReference\n2\nB\n10\n10\n20\n20\n30\n0\n41\n2\n42\n-1\n50\n90\n";
        var result = await new DxfPlanUnderlayReader().ReadAsync(Dxf(insert, block));
        var line = (UnderlayLine)result.Primitives.Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.SuggestedUnits, Is.EqualTo(UnderlayUnits.Millimeters));
            Assert.That(line.Start.X, Is.EqualTo(10).Within(1e-6));
            Assert.That(line.Start.Y, Is.EqualTo(20).Within(1e-6));
            Assert.That(line.End.X, Is.EqualTo(10).Within(1e-6));
            Assert.That(line.End.Y, Is.EqualTo(2020).Within(1e-6));
        });
    }

    [Test]
    public async Task ReadsClosedPolylineWithBulge()
    {
        var poly = "0\nLWPOLYLINE\n100\nAcDbEntity\n8\n0\n100\nAcDbPolyline\n90\n2\n70\n1\n10\n0\n20\n0\n42\n0\n10\n2\n20\n0\n42\n1\n";
        var result = await new DxfPlanUnderlayReader().ReadAsync(Dxf(poly));
        Assert.That(result.Primitives, Has.Length.EqualTo(2));
        var arc = (UnderlayArc)result.Primitives[1];
        Assert.That(arc.Center.X, Is.EqualTo(1).Within(1e-9));
        Assert.That(arc.SweepAngle, Is.EqualTo(Math.PI).Within(1e-9));
    }

    [Test]
    public async Task PreservesArcAxesThroughNestedNonuniformTransforms()
    {
        var inner = "0\nBLOCK\n100\nAcDbEntity\n8\n0\n100\nAcDbBlockBegin\n2\nINNER\n70\n0\n10\n0\n20\n0\n30\n0\n" +
            "0\nLWPOLYLINE\n100\nAcDbEntity\n8\n0\n100\nAcDbPolyline\n90\n2\n70\n0\n10\n0\n20\n0\n42\n1\n10\n2\n20\n0\n0\nENDBLK\n";
        var outer = "0\nBLOCK\n100\nAcDbEntity\n8\n0\n100\nAcDbBlockBegin\n2\nOUTER\n70\n0\n10\n0\n20\n0\n30\n0\n" +
            "0\nINSERT\n100\nAcDbEntity\n8\n0\n100\nAcDbBlockReference\n2\nINNER\n10\n1\n20\n2\n41\n2\n42\n-3\n50\n90\n0\nENDBLK\n";
        var insert = "0\nINSERT\n100\nAcDbEntity\n8\n0\n100\nAcDbBlockReference\n2\nOUTER\n10\n10\n20\n20\n41\n1\n42\n1\n50\n0\n";
        var drawing = await new DxfPlanUnderlayReader().ReadAsync(Dxf(insert, inner + outer));
        var arc = (UnderlayArc)drawing.Primitives.Single();
        Assert.Multiple(() =>
        {
            Assert.That(arc.Center.X, Is.EqualTo(11).Within(1e-6));
            Assert.That(arc.Center.Y, Is.EqualTo(24).Within(1e-6));
            Assert.That(arc.AxisX.X, Is.EqualTo(0).Within(1e-6));
            Assert.That(arc.AxisX.Y, Is.EqualTo(2).Within(1e-6));
            Assert.That(arc.AxisY.X, Is.EqualTo(3).Within(1e-6));
            Assert.That(arc.AxisY.Y, Is.EqualTo(0).Within(1e-6));
        });
    }

    [Test]
    public void TessellatedArcStaysWithinOneMillimeterAfterNonuniformScale()
    {
        var arc = new UnderlayArc(new(4, 5), new(20, 10), new(-7, 14), 0, Math.PI);
        var points = SceneView.UnderlayPoints(arc).ToArray();
        for (var i = 0; i < points.Length - 1; i++)
        {
            var angle = arc.StartAngle + arc.SweepAngle * (i + 0.5) / (points.Length - 1);
            var exact = new RoomPoint(arc.Center.X + Math.Cos(angle) * arc.AxisX.X + Math.Sin(angle) * arc.AxisY.X,
                arc.Center.Y + Math.Cos(angle) * arc.AxisX.Y + Math.Sin(angle) * arc.AxisY.Y);
            var midpoint = new RoomPoint((points[i].X + points[i + 1].X) / 2, (points[i].Y + points[i + 1].Y) / 2);
            Assert.That(double.Hypot(exact.X - midpoint.X, exact.Y - midpoint.Y), Is.LessThanOrEqualTo(0.001));
        }
    }
}
