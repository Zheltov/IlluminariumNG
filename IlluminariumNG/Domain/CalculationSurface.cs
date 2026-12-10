namespace IlluminariumNG.Domain;

internal readonly record struct ScenePoint(double X, double Y, double Z)
{
    public static ScenePoint operator +(ScenePoint a, ScenePoint b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static ScenePoint operator -(ScenePoint a, ScenePoint b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static ScenePoint operator *(ScenePoint point, double scale) => new(point.X * scale, point.Y * scale, point.Z * scale);

    public double Dot(ScenePoint other) => X * other.X + Y * other.Y + Z * other.Z;
}

internal sealed record CalculationSurface(string Name, ScenePoint Origin, double Width, double Length,
    bool IsVertical, double Azimuth, double Step)
{
    public const int MaxCells = 100_000;

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
            return "Введите название поверхности.";
        if (!double.IsFinite(Origin.X) || !double.IsFinite(Origin.Y) || !double.IsFinite(Origin.Z) ||
            !double.IsFinite(Azimuth))
        {
            return "Координаты и азимут должны быть конечными числами.";
        }

        if (!double.IsFinite(Width) || !double.IsFinite(Length) || !double.IsFinite(Step) ||
            Width <= 0 || Length <= 0 || Step <= 0)
        {
            return "Размеры и шаг должны быть конечными положительными числами.";
        }

        if (Intervals(Width) * Intervals(Length) > MaxCells)
            return "Сетка превышает 100 000 ячеек. Увеличьте шаг.";

        var grid = CreateGrid();
        foreach (var point in new[] { grid.At(grid.Columns, 0), grid.At(0, grid.Rows), grid.At(grid.Columns, grid.Rows) })
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z))
                return "Углы поверхности выходят за допустимый диапазон координат.";
        }

        return null;
    }

    public CalculationGrid CreateGrid()
    {
        var angle = Azimuth % 360 * Math.PI / 180;
        var x = Math.Cos(angle);
        var y = Math.Sin(angle);
        var columns = (int)Intervals(Width);
        var rows = (int)Intervals(Length);
        return new(Origin, new(x, y, 0), IsVertical ? new(0, 0, 1) : new(-y, x, 0),
            IsVertical ? new(y, -x, 0) : new(0, 0, 1), Width, Length, columns, rows);
    }

    private double Intervals(double length) => Math.Max(1, Math.Ceiling(length / Step));
}

internal sealed record CalculationGrid(ScenePoint Origin, ScenePoint Across, ScenePoint Along, ScenePoint Normal,
    double Width, double Length, int Columns, int Rows)
{
    public bool IsVertical => Normal.Z == 0;

    public static CalculationGrid WorkPlane(Room room) =>
        new(new(room.MinX, room.MinY, Room.WorkHeight), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1),
            room.Width, room.Depth, Illuminance.Columns, Illuminance.Rows);

    public ScenePoint At(double column, double row) =>
        Origin + Across * (column / Columns * Width) + Along * (row / Rows * Length);
}
