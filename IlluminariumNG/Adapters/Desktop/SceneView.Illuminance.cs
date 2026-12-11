using Avalonia;
using Avalonia.Media;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Desktop;

internal static class IlluminancePalette
{
    private static readonly IBrush[] Bands =
    [
        Brush.Parse("#303F79"), Brush.Parse("#325B91"), Brush.Parse("#317A9B"),
        Brush.Parse("#2B969B"), Brush.Parse("#41AB8C"), Brush.Parse("#80BE78"),
        Brush.Parse("#CFCC72"), Brush.Parse("#F6DC82")
    ];

    public static IBrush ForBand(int band) => Bands[band];
}

internal sealed partial class SceneView
{
    private readonly Pen _mapSelectionShadow = new(Brushes.Black, 4);
    private readonly Pen _mapSelection = new(Brushes.White, 2);
    private bool _pendingMapClick;
    private double[,]? _pressedMap;

    internal bool CanShowIlluminance(CalculationGrid grid) => grid.IsVertical
        ? orbitView && Math.Abs(Math.Cos(_angle) * grid.Across.X - Math.Sin(_angle) * grid.Across.Y) > 1e-6
        : !orbitView || Math.Abs(Math.Sin(_elevation)) > 1e-6;

    private Point ProjectCell(CalculationGrid grid, double column, double row)
    {
        var point = grid.At(column, row);
        return Project(point.X, point.Y, orbitView ? point.Z : 0);
    }

    private StreamGeometry CellShape(CalculationGrid grid, int column, int row) =>
        Shape([ProjectCell(grid, column, row), ProjectCell(grid, column + 1, row),
            ProjectCell(grid, column + 1, row + 1), ProjectCell(grid, column, row + 1)]);

    private void DrawIlluminance(DrawingContext context)
    {
        var map = editor.IlluminanceMap;
        if (map.Grid is not { } grid || map.Values is not { } values || map.Maximum is null || !CanShowIlluminance(grid))
            return;

        using var clipping = grid.IsVertical ? default : context.PushGeometryClip(RoomFace(orbitView ? grid.Origin.Z : 0));
        for (var y = 0; y < grid.Rows; y++)
        {
            for (var x = 0; x < grid.Columns; x++)
            {
                var value = values[x, y];
                if (double.IsFinite(value))
                    context.DrawGeometry(IlluminancePalette.ForBand(map.BandOf(value)), null, CellShape(grid, x, y));
            }
        }

        if (map.SelectedCell is { } cell)
        {
            var shape = CellShape(grid, cell.Column, cell.Row);
            context.DrawGeometry(null, _mapSelectionShadow, shape);
            context.DrawGeometry(null, _mapSelection, shape);
        }
    }

    private IlluminanceCell? IlluminanceAt(Point point)
    {
        var map = editor.IlluminanceMap;
        if (!new Rect(Bounds.Size).Contains(point) || map.Grid is not { } grid || !CanShowIlluminance(grid))
            return null;

        var origin = ProjectCell(grid, 0, 0);
        var across = ProjectCell(grid, grid.Columns, 0) - origin;
        var along = ProjectCell(grid, 0, grid.Rows) - origin;
        var offset = point - origin;
        var determinant = across.X * along.Y - across.Y * along.X;
        if (determinant == 0)
            return null;

        var column = (offset.X * along.Y - offset.Y * along.X) / determinant * grid.Columns;
        var row = (across.X * offset.Y - across.Y * offset.X) / determinant * grid.Rows;
        var cell = map.ReadAt(column, row);
        if (cell is null || grid.IsVertical)
            return cell;

        var position = grid.At(column, row);
        return editor.Room.Contains(new RoomPoint(position.X, position.Y)) ? cell : null;
    }
}
