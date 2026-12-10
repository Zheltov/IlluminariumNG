namespace IlluminariumNG.Domain;

internal enum ReflectionQuality { Fast, Accurate }

internal sealed record PhotonMappingSettings(int PhotonCount = 50_000, int Neighbors = 50,
    int AzimuthSamples = 16, int ZenithSamples = 8, double MaxRadius = 2, int MaxReflections = 128,
    int MinimumNeighbors = 6)
{
    public static PhotonMappingSettings For(ReflectionQuality quality) =>
        quality == ReflectionQuality.Accurate ? new(160_000, 100, 32, 16) : new();
}

internal sealed class DiffuseReflections
{
    private readonly IRayIntersections _scene;
    private readonly IReadOnlyDictionary<Guid, RgbReflectance> _materials;
    private readonly PhotonMap _map;
    private readonly PhotonMappingSettings _settings;
    private readonly (ScenePoint Direction, double Weight)[] _samples;

    internal DiffuseReflections(IRayIntersections scene, IReadOnlyDictionary<Guid, RgbReflectance> materials,
        PhotonMap map, PhotonMappingSettings settings)
    {
        _scene = scene;
        _materials = materials;
        _map = map;
        _settings = settings;
        _samples = [.. GatherDirections(settings)];
    }

    public static DiffuseReflections Prepare(Room room, IReadOnlyList<Luminaire> lights, IRayIntersections scene,
        IReadOnlyDictionary<Guid, RgbReflectance> materials, PhotonMappingSettings settings, CancellationToken cancellation)
    {
        var photons = new Dictionary<RaySurface, List<Photon>>();
        if (lights.Count > 0 && materials.Values.Any(value => value != default))
        {
            var sources = new PhotonSources(room, lights, cancellation);
            if (sources.Flux > 0)
                Trace(sources, scene, materials, settings, photons, cancellation);
        }

        return new(scene, materials, new(photons, cancellation), settings);
    }

    public PhotonFlux At(ScenePoint position, ScenePoint normal, CancellationToken cancellation = default)
    {
        if (_map.IsEmpty)
            return default;

        var frame = new Hemisphere(normal);
        Span<PhotonMap.Neighbor> neighbors = stackalloc PhotonMap.Neighbor[_settings.Neighbors];
        var total = default(PhotonFlux);
        foreach (var (direction, weight) in _samples)
        {
            cancellation.ThrowIfCancellationRequested();
            var hit = _scene.Intersect(position, frame.World(direction));
            if (hit is { } point && _materials.TryGetValue(point.Surface.MaterialSurface, out var material))
            {
                var luminance = _map.EstimateRadiance(point, material, _settings.MaxRadius, _settings.MinimumNeighbors, neighbors);
                total += luminance * weight;
            }
        }

        return total;
    }

    private static void Trace(PhotonSources sources, IRayIntersections scene, IReadOnlyDictionary<Guid, RgbReflectance> materials,
        PhotonMappingSettings settings, Dictionary<RaySurface, List<Photon>> photons, CancellationToken cancellation)
    {
        var random = new Random(70237);
        var emitted = sources.Flux / settings.PhotonCount / 3;
        for (var i = 0; i < settings.PhotonCount; i++)
        {
            var (origin, direction) = sources.Sample(random);
            var flux = new PhotonFlux(emitted, emitted, emitted);
            for (var depth = 0; depth < settings.MaxReflections; depth++)
            {
                cancellation.ThrowIfCancellationRequested();
                var hit = scene.Intersect(origin, direction);
                if (hit is not { } point || !materials.TryGetValue(point.Surface.MaterialSurface, out var material) ||
                    material == default)
                {
                    break;
                }

                if (!photons.TryGetValue(point.Surface, out var surface))
                {
                    surface = [];
                    photons.Add(point.Surface, surface);
                }

                surface.Add(new(point.Position, flux));
                var probability = Math.Max(material.R, Math.Max(material.G, material.B));
                if (random.NextDouble() >= probability)
                    break;

                flux = flux.Through(material) * (1 / probability);
                if (flux.Sum == 0)
                    break;

                origin = point.Position;
                direction = new Hemisphere(point.Normal).SampleCosine(random);
            }
        }
    }

    private static IEnumerable<(ScenePoint Direction, double Weight)> GatherDirections(PhotonMappingSettings settings)
    {
        var thetaStep = Math.PI / 2 / settings.ZenithSamples;
        var phiStep = 2 * Math.PI / settings.AzimuthSamples;
        for (var row = 0; row < settings.ZenithSamples; row++)
        {
            var (sine, cosine) = Math.SinCos((row + 0.5) * thetaStep);
            var low = Math.Sin(row * thetaStep);
            var high = Math.Sin((row + 1) * thetaStep);
            var weight = phiStep * (high * high - low * low) / 2;
            for (var column = 0; column < settings.AzimuthSamples; column++)
            {
                var (sinPhi, cosPhi) = Math.SinCos((column + 0.5) * phiStep);
                yield return (new(sine * cosPhi, sine * sinPhi, cosine), weight);
            }
        }
    }

    private readonly struct Hemisphere
    {
        private readonly ScenePoint _normal;
        private readonly ScenePoint _tangent;
        private readonly ScenePoint _bitangent;

        public Hemisphere(ScenePoint normal)
        {
            _normal = normal;
            var length = double.Hypot(normal.X, normal.Y);
            _tangent = length == 0 ? new(1, 0, 0) : new(-normal.Y / length, normal.X / length, 0);
            _bitangent = new(-normal.Z * _tangent.Y, normal.Z * _tangent.X, normal.X * _tangent.Y - normal.Y * _tangent.X);
        }

        public ScenePoint World(ScenePoint local) => _tangent * local.X + _bitangent * local.Y + _normal * local.Z;

        public ScenePoint SampleCosine(Random random)
        {
            var radial = random.NextDouble();
            var radius = Math.Sqrt(radial);
            var (sine, cosine) = Math.SinCos(2 * Math.PI * random.NextDouble());
            return World(new(radius * cosine, radius * sine, Math.Sqrt(1 - radial)));
        }
    }
}
