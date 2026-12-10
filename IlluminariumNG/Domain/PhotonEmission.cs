namespace IlluminariumNG.Domain;

internal sealed class PhotonEmission
{
    private const int AngularSteps = 64;
    private const double Radians = Math.PI / 180;
    private readonly Cell[] _cells;
    private readonly double[] _cumulative;

    private readonly record struct Cell(double CosMin, double CosMax, double AzimuthMin, double AzimuthMax);

    public PhotonEmission(Photometry photometry, CancellationToken cancellation = default)
    {
        var (cosines, azimuths) = Coordinates(photometry, cancellation);
        var cells = new List<Cell>();
        var cumulative = new List<double>();
        var flux = 0d;
        for (var row = 1; row < cosines.Length; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            var gamma = Math.Acos((cosines[row - 1] + cosines[row]) / 2) / Radians;
            for (var column = 1; column < azimuths.Length; column++)
            {
                var (min, max) = (azimuths[column - 1], azimuths[column]);
                var solidAngle = (max - min) * Radians * (cosines[row] - cosines[row - 1]);
                var cellFlux = photometry.Intensity(gamma, (min + max) / 2) * solidAngle;
                if (cellFlux <= 0)
                    continue;

                flux += cellFlux;
                cells.Add(new(cosines[row - 1], cosines[row], min * Radians, max * Radians));
                cumulative.Add(flux);
            }
        }

        _cells = [.. cells];
        _cumulative = [.. cumulative];
        Flux = flux;
    }

    public double Flux { get; }

    public ScenePoint Sample(Random random)
    {
        var index = Array.BinarySearch(_cumulative, random.NextDouble() * Flux);
        var cell = _cells[index < 0 ? ~index : index];
        var cosine = double.Lerp(cell.CosMin, cell.CosMax, random.NextDouble());
        var (sinAzimuth, cosAzimuth) = Math.SinCos(double.Lerp(cell.AzimuthMin, cell.AzimuthMax, random.NextDouble()));
        var sine = Math.Sqrt(1 - cosine * cosine);
        return new(sine * cosAzimuth, sine * sinAzimuth, cosine);
    }

    private static (double[] Cosines, double[] Azimuths) Coordinates(Photometry photometry,
        CancellationToken cancellation)
    {
        var vertical = photometry.Vertical;
        if (photometry.Type == PhotometricType.B)
        {
            var cosines = UniformBreaks(0, 1);
            var azimuths = UniformBreaks(0, 360);
            IncludePeakByProjection(photometry, cosines, azimuths, cancellation);
            return ([.. cosines], [.. azimuths]);
        }

        var offset = photometry.Type == PhotometricType.A ? 90 : 0;
        var min = Math.Cos((vertical[^1] + offset) * Radians);
        var max = Math.Cos((vertical[0] + offset) * Radians);
        var zenith = UniformBreaks(min, max);
        var azimuth = UniformBreaks(0, 360);
        foreach (var angle in SampleKnots(vertical))
            zenith.Add(Math.Cos((angle + offset) * Radians));

        foreach (var angle in SampleKnots(photometry.Horizontal))
        {
            azimuth.Add(Wrap(angle));
            azimuth.Add(Wrap(-angle));
            if (photometry.Type == PhotometricType.C)
            {
                azimuth.Add(Wrap(180 - angle));
                azimuth.Add(Wrap(180 + angle));
            }
        }

        return ([.. zenith], [.. azimuth]);
    }

    private static SortedSet<double> UniformBreaks(double min, double max) =>
        [.. Enumerable.Range(0, AngularSteps + 1).Select(i => double.Lerp(min, max, (double)i / AngularSteps))];

    private static IEnumerable<double> SampleKnots(double[] angles)
    {
        var stride = Math.Max(1, angles.Length / 256);
        for (var i = 0; i < angles.Length; i += stride)
            yield return angles[i];
    }

    private static double Wrap(double degrees) => (degrees + 360) % 360;

    // Type B angles are measured in two planes. Include a projected interior
    // direction near the peak so a narrow lobe has cells in the spherical table.
    private static void IncludePeakByProjection(Photometry photometry, SortedSet<double> cosines,
        SortedSet<double> azimuths, CancellationToken cancellation)
    {
        var peak = 0d;
        var column = 0;
        var row = 0;
        for (var j = 0; j < photometry.Candela.Length; j++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var i = 0; i < photometry.Candela[j].Length; i++)
            {
                if (photometry.Candela[j][i] <= peak)
                    continue;
                peak = photometry.Candela[j][i];
                (column, row) = (j, i);
            }
        }

        if (peak == 0)
            return;

        static IEnumerable<double> SubdivideAdjacentAngles(double[] angles, int index)
        {
            var low = angles[Math.Max(0, index - 1)];
            var high = angles[Math.Min(angles.Length - 1, index + 1)];
            const int steps = 8;
            for (var i = 0; i <= steps; i++)
                yield return double.Lerp(low, high, (double)i / steps);
        }

        var horizontalAngles = SubdivideAdjacentAngles(photometry.Horizontal, column).ToArray();
        foreach (var vertical in SubdivideAdjacentAngles(photometry.Vertical, row))
        {
            foreach (var horizontal in horizontalAngles)
            {
                var x = Math.Tan(vertical * Radians);
                var y = -Math.Tan(horizontal * Radians);
                cosines.Add(1 / Math.Sqrt(1 + x * x + y * y));
                var azimuth = Math.Atan2(y, x) / Radians;
                azimuths.Add(Wrap(azimuth));
                azimuths.Add(Wrap(-azimuth));
                azimuths.Add(Wrap(180 - azimuth));
                azimuths.Add(Wrap(180 + azimuth));
            }
        }
    }
}

internal sealed class PhotonSources
{
    private readonly (PhotonEmission Emission, ScenePoint Origin, LuminaireRotation Rotation)[] _sources;
    private readonly double[] _cumulative;

    public PhotonSources(Room room, IReadOnlyList<Luminaire> lights, CancellationToken cancellation)
    {
        var distributions = new Dictionary<Photometry, PhotonEmission>();
        var sources = new List<(PhotonEmission, ScenePoint, LuminaireRotation)>();
        var cumulative = new List<double>();
        var flux = 0d;
        foreach (var light in lights)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!distributions.TryGetValue(light.Distribution, out var emission))
            {
                emission = new PhotonEmission(light.Distribution, cancellation);
                distributions.Add(light.Distribution, emission);
            }

            if (emission.Flux == 0)
                continue;

            flux += emission.Flux;
            sources.Add((emission, new(light.Position.X, light.Position.Y, light.Placement.HeightIn(room)),
                new(light.Placement)));
            cumulative.Add(flux);
        }

        _sources = [.. sources];
        _cumulative = [.. cumulative];
        Flux = flux;
    }

    public double Flux { get; }

    public (ScenePoint Origin, ScenePoint Direction) Sample(Random random)
    {
        var index = Array.BinarySearch(_cumulative, random.NextDouble() * Flux);
        var (emission, origin, rotation) = _sources[index < 0 ? ~index : index];
        return (origin, rotation.WorldDirection(emission.Sample(random)));
    }
}
