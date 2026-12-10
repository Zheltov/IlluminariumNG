using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal readonly record struct IlluminanceCell(int Column, int Row, ScenePoint Position, double Lux);
internal enum IlluminanceComponent { Total, Direct, Reflected }

internal readonly record struct IlluminanceStatistics(double Minimum, double Average, double Maximum)
{
    public double? Uniformity => Average == 0 ? null : Minimum / Average;

    public static IlluminanceStatistics? Read(double[,] values)
    {
        var count = 0;
        var minimum = double.PositiveInfinity;
        var average = 0d;
        var maximum = double.NegativeInfinity;
        foreach (var value in values)
        {
            if (!double.IsFinite(value))
                continue;

            minimum = Math.Min(minimum, value);
            maximum = Math.Max(maximum, value);
            average += (value - average) / ++count;
        }

        return count == 0 ? null : new(minimum, average, maximum);
    }
}

internal sealed class IlluminanceMapViewModel
{
    public const int BandCount = 8;
    private IlluminanceResult? _result;
    private (int Column, int Row)? _selected;
    private IlluminanceStatistics? _total;
    private IlluminanceStatistics? _direct;
    private IlluminanceStatistics? _reflected;

    public CalculationGrid? Grid { get; private set; }
    public IlluminanceComponent Component { get; private set; }
    public bool HasComponents => _total.HasValue || _direct.HasValue || _reflected.HasValue;
    public double[,]? Values => Component switch
    {
        IlluminanceComponent.Total => _result?.Total,
        IlluminanceComponent.Direct => _result?.Direct,
        IlluminanceComponent.Reflected => _result?.Reflected,
        _ => null
    };
    public IlluminanceStatistics? Statistics => Component switch
    {
        IlluminanceComponent.Total => _total,
        IlluminanceComponent.Direct => _direct,
        IlluminanceComponent.Reflected => _reflected,
        _ => null
    };
    public double? Maximum => Statistics?.Maximum;
    public IlluminanceCell? SelectedCell => _selected is { } cell ? ReadAt(cell.Column + 0.5, cell.Row + 0.5) : null;

    public void Show(CalculationGrid? grid, IlluminanceResult? result)
    {
        if (ReferenceEquals(Grid, grid) && ReferenceEquals(_result, result))
            return;

        Grid = grid;
        _result = result;
        _selected = null;
        Component = IlluminanceComponent.Total;
        _total = result is null ? null : IlluminanceStatistics.Read(result.Total);
        _direct = result is null ? null : ReferenceEquals(result.Total, result.Direct) ? _total : IlluminanceStatistics.Read(result.Direct);
        _reflected = result is null ? null : IlluminanceStatistics.Read(result.Reflected);
    }

    public bool SelectComponent(IlluminanceComponent component)
    {
        if (!HasComponents || Component == component)
            return false;

        Component = component;
        return true;
    }

    public int BandOf(double lux) => Maximum is > 0 and var maximum
        ? Math.Min((int)(Math.Clamp(lux / maximum, 0, 1) * BandCount), BandCount - 1)
        : 0;

    public IlluminanceCell? ReadAt(double column, double row)
    {
        if (Grid is not { } grid || Values is not { } values ||
            !(column >= 0 && column < grid.Columns && row >= 0 && row < grid.Rows))
        {
            return null;
        }

        var x = (int)column;
        var y = (int)row;
        var lux = values[x, y];
        return double.IsFinite(lux) ? new(x, y, grid.At(x + 0.5, y + 0.5), lux) : null;
    }

    public bool Select(IlluminanceCell? cell)
    {
        (int Column, int Row)? coordinate = cell is { } value ? (value.Column, value.Row) : null;
        if (_selected == coordinate)
            return false;

        _selected = coordinate;
        return true;
    }
}
