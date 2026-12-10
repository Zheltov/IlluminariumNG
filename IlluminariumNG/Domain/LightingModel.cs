using System.Numerics;

namespace IlluminariumNG.Domain;

internal record Luminaire(Vector2 Position, Photometry Distribution, LuminairePlacement Placement = default);
internal enum PhotometricType { C = 1, B = 2, A = 3 }

internal sealed record Photometry(double[] Vertical, double[] Horizontal, double[][] Candela,
    PhotometricType Type = PhotometricType.C)
{
    public static Photometry Sample { get; } = new([0, 30, 60, 90], [0], [[780, 550, 130, 0]]);

    public double Intensity(double vertical, double horizontal)
    {
        if (Type == PhotometricType.A)
        {
            vertical -= 90;
            horizontal = horizontal <= 180 ? -horizontal : 360 - horizontal;
        }
        else if (Type == PhotometricType.B)
        {
            var gamma = vertical * Math.PI / 180;
            var azimuth = horizontal * Math.PI / 180;
            var radial = Math.Sin(gamma);
            var down = Math.Cos(gamma);
            vertical = Math.Atan2(radial * Math.Cos(azimuth), down) * 180 / Math.PI;
            horizontal = Math.Atan2(-radial * Math.Sin(azimuth), down) * 180 / Math.PI;
            if (Vertical[0] == 0)
                vertical = Math.Abs(vertical);
        }

        if (Type != PhotometricType.C)
        {
            if (Horizontal[0] == 0)
                horizontal = Math.Abs(horizontal);
        }
        else if (Horizontal[0] == 90)
        {
            // The measured half is reflected across the C90–C270 plane.
            if (horizontal < 90)
                horizontal = 180 - horizontal;
            else if (horizontal > 270)
                horizontal = 540 - horizontal;
        }
        else
        {
            if (Horizontal[^1] is 90 or 180 && horizontal > 180)
                horizontal = 360 - horizontal;
            if (Horizontal[^1] == 90 && horizontal > 90)
                horizontal = 180 - horizontal;
        }

        if (vertical < Vertical[0] || vertical > Vertical[^1] ||
            Horizontal.Length > 1 && (horizontal < Horizontal[0] || horizontal > Horizontal[^1]))
        {
            return 0;
        }

        var (v0, v1, t) = Interval(Vertical, vertical);
        var (h0, h1, u) = Interval(Horizontal, horizontal);
        var lower = double.Lerp(Candela[h0][v0], Candela[h0][v1], t);
        var upper = double.Lerp(Candela[h1][v0], Candela[h1][v1], t);
        return double.Lerp(lower, upper, u);
    }

    public static bool HasValidAngles(PhotometricType type, double[] vertical, double[] horizontal)
    {
        if (vertical.Length < 2 || horizontal.Length < 1 ||
            !Increasing(vertical) || !Increasing(horizontal))
        {
            return false;
        }

        return type switch
        {
            PhotometricType.C => vertical[0] >= 0 && vertical[^1] <= 180 &&
                (horizontal[0] == 0 && horizontal[^1] is 0 or 90 or 180 or 360 ||
                 horizontal[0] == 90 && horizontal[^1] == 270),
            PhotometricType.A or PhotometricType.B => vertical[0] is -90 or 0 && vertical[^1] == 90 &&
                horizontal[0] is -90 or 0 && horizontal[^1] == 90,
            _ => false
        };
    }

    private static bool Increasing(double[] angles) =>
        angles.All(double.IsFinite) && angles.Zip(angles.Skip(1)).All(pair => pair.First < pair.Second);

    private static (int Lower, int Upper, double Fraction) Interval(double[] angles, double angle)
    {
        if (angles.Length == 1)
            return (0, 0, 0);
        var index = Array.BinarySearch(angles, angle);
        if (index >= 0)
            return (index, index, 0);
        var upper = ~index;
        var lower = upper - 1;
        return (lower, upper, (angle - angles[lower]) / (angles[upper] - angles[lower]));
    }
}

internal sealed record IlluminanceResult(double[,] Direct, double[,] Reflected, double[,] Total)
{
    public static IlluminanceResult FromDirect(double[,] direct)
    {
        var reflected = new double[direct.GetLength(0), direct.GetLength(1)];
        for (var y = 0; y < direct.GetLength(1); y++)
        {
            for (var x = 0; x < direct.GetLength(0); x++)
            {
                if (double.IsNaN(direct[x, y]))
                    reflected[x, y] = double.NaN;
            }
        }

        return new(direct, reflected, direct);
    }
}

internal static class Illuminance
{
    public const int Columns = 32;
    public const int Rows = 24;

    public static double Mean(double[,] result) =>
        result.Cast<double>().Where(double.IsFinite).DefaultIfEmpty(double.NaN).Average();

    public static double[,] Calculate(Room room, IReadOnlyList<Luminaire> lights, CancellationToken cancellation) =>
        Calculate(room, lights, CalculationGrid.WorkPlane(room), cancellation);

    public static double[,] Calculate(Room room, IReadOnlyList<Luminaire> lights, CalculationGrid grid,
        CancellationToken cancellation, IRayVisibility? visibility = null, IProgress<int>? progress = null) =>
        CalculateWithReflections(room, lights, grid, visibility, progress, null, cancellation).Direct;

    public static IlluminanceResult CalculateWithReflections(Room room, IReadOnlyList<Luminaire> lights, CalculationGrid grid,
        IRayVisibility? visibility, IProgress<int>? progress, DiffuseReflections? reflections, CancellationToken cancellation)
    {
        var result = new double[grid.Columns, grid.Rows];
        var reflected = new double[grid.Columns, grid.Rows];
        var combined = reflections is null ? result : new double[grid.Columns, grid.Rows];
        var sources = lights.Select(light => (
            light.Position, light.Distribution,
            Height: light.Placement.HeightIn(room),
            Rotation: new LuminaireRotation(light.Placement))).ToArray();
        var total = grid.Columns * grid.Rows;
        var lastPercent = -1;
        for (var y = 0; y < grid.Rows; y++)
        {
            for (var x = 0; x < grid.Columns; x++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (progress is not null)
                {
                    var percent = (y * grid.Columns + x) * 100 / total;
                    if (percent != lastPercent)
                    {
                        progress.Report(percent);
                        lastPercent = percent;
                    }
                }

                var point = grid.At(x + 0.5, y + 0.5);
                if (point.Z < 0 || point.Z > room.Height || !room.Contains(new RoomPoint(point.X, point.Y)))
                {
                    result[x, y] = reflected[x, y] = combined[x, y] = double.NaN;
                    continue;
                }

                foreach (var (Position, Distribution, Height, Rotation) in sources)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var dx = point.X - Position.X;
                    var dy = point.Y - Position.Y;
                    var dz = point.Z - Height;
                    var incidence = -(dx * grid.Normal.X + dy * grid.Normal.Y + dz * grid.Normal.Z);
                    if (incidence <= 0)
                        continue;

                    if (visibility?.IsBlocked(new ScenePoint(Position.X, Position.Y, Height), point) == true)
                        continue;

                    var distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    var cosine = incidence / distance;
                    var (gamma, azimuth) = Rotation.LocalAngles(dx, dy, dz, distance);
                    result[x, y] += Distribution.Intensity(gamma, azimuth) * cosine / (distance * distance);
                }

                if (reflections is not null)
                {
                    reflected[x, y] = reflections.At(point, grid.Normal, cancellation).Sum;
                    combined[x, y] = result[x, y] + reflected[x, y];
                }
            }
        }

        cancellation.ThrowIfCancellationRequested();
        progress?.Report(100);
        return new(result, reflected, combined);
    }
}
