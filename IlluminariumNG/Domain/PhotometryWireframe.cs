namespace IlluminariumNG.Domain;

internal sealed class PhotometryWireframe
{
    private const int Meridians = 36;
    private const int Rings = 19;
    public IReadOnlyList<ScenePoint> Vertices { get; }
    public IReadOnlyList<(int A, int B)> Edges { get; }

    public ScenePoint WorldVertex(int index, LuminairePlacement placement, ScenePoint origin, double scale) =>
        origin + new LuminaireRotation(placement).WorldDirection(Vertices[index]) * scale;

    private PhotometryWireframe(ScenePoint[] vertices, (int A, int B)[] edges)
    {
        Vertices = vertices;
        Edges = edges;
    }

    public static PhotometryWireframe Create(Photometry photometry)
    {
        var samples = new List<(double Gamma, double Azimuth, double Intensity)>();
        for (var ring = 0; ring < Rings; ring++)
        {
            for (var meridian = 0; meridian < Meridians; meridian++)
                samples.Add((ring * 10, meridian * 10, photometry.Intensity(ring * 10, meridian * 10)));
        }

        var peak = 0d;
        var peakVertical = 0d;
        var peakHorizontal = 0d;
        for (var h = 0; h < photometry.Horizontal.Length; h++)
        {
            for (var v = 0; v < photometry.Vertical.Length; v++)
            {
                if (photometry.Candela[h][v] <= peak)
                    continue;
                peak = photometry.Candela[h][v];
                peakVertical = photometry.Vertical[v];
                peakHorizontal = photometry.Horizontal[h];
            }
        }

        if (peak > 0)
        {
            var (gamma, azimuth) = PeakAngles(photometry.Type, peakVertical, peakHorizontal);
            samples.Add((gamma, azimuth, photometry.Intensity(gamma, azimuth)));
        }

        var maximum = samples.Max(sample => sample.Intensity);
        if (maximum <= 0)
            return new([], []);

        var vertices = samples.Select(sample => Direction(sample.Gamma, sample.Azimuth) * (sample.Intensity / maximum)).ToArray();
        var edges = new List<(int A, int B)>();
        for (var ring = 0; ring < Rings; ring++)
        {
            for (var meridian = 0; meridian < Meridians; meridian++)
            {
                var index = ring * Meridians + meridian;
                edges.Add((index, ring * Meridians + (meridian + 1) % Meridians));
                if (ring + 1 < Rings)
                    edges.Add((index, index + Meridians));
            }
        }

        if (samples.Count > Rings * Meridians)
        {
            var (Gamma, Azimuth, Intensity) = samples[^1];
            var ring = Math.Clamp((int)Math.Round(Gamma / 10), 0, Rings - 1);
            var meridian = (int)Math.Round(Azimuth / 10) % Meridians;
            edges.Add((vertices.Length - 1, ring * Meridians + meridian));
        }

        return new(vertices, [.. edges]);
    }

    internal static ScenePoint Direction(double gamma, double azimuth)
    {
        var g = gamma * Math.PI / 180;
        var a = azimuth * Math.PI / 180;
        return new(Math.Sin(g) * Math.Cos(a), Math.Sin(g) * Math.Sin(a), Math.Cos(g));
    }

    internal static (double Gamma, double Azimuth) PeakAngles(PhotometricType type, double vertical, double horizontal)
    {
        if (type == PhotometricType.C)
            return (vertical, (horizontal + 360) % 360);
        if (type == PhotometricType.A)
            return (vertical + 90, (-horizontal + 360) % 360);

        var v = vertical * Math.PI / 180;
        var h = horizontal * Math.PI / 180;
        var x = Math.Sin(v) * Math.Cos(h);
        var y = -Math.Sin(h) * Math.Cos(v);
        var z = Math.Cos(v) * Math.Cos(h);
        var length = Math.Sqrt(x * x + y * y + z * z);
        var gamma = Math.Acos(Math.Clamp(z / length, -1, 1)) * 180 / Math.PI;
        var azimuth = (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
        return (gamma, azimuth);
    }
}
