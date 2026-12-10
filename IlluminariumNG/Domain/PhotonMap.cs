namespace IlluminariumNG.Domain;

internal readonly record struct PhotonFlux(double R, double G, double B)
{
    public double Sum => R + G + B;

    public PhotonFlux Through(RgbReflectance reflectance) =>
        new(R * reflectance.R, G * reflectance.G, B * reflectance.B);

    public static PhotonFlux operator +(PhotonFlux a, PhotonFlux b) => new(a.R + b.R, a.G + b.G, a.B + b.B);
    public static PhotonFlux operator *(PhotonFlux value, double scale) => new(value.R * scale, value.G * scale, value.B * scale);
}

internal readonly record struct Photon(ScenePoint Position, PhotonFlux Flux);

internal sealed class PhotonMap
{
    internal readonly record struct Neighbor(int Index, double DistanceSquared);
    private readonly Dictionary<RaySurface, SurfaceIndex> _surfaces = [];

    public PhotonMap(Dictionary<RaySurface, List<Photon>> photons, CancellationToken cancellation)
    {
        foreach (var (surface, points) in photons)
        {
            cancellation.ThrowIfCancellationRequested();
            _surfaces.Add(surface, new(points, cancellation));
        }
    }

    public bool IsEmpty => _surfaces.Count == 0;

    public PhotonFlux EstimateRadiance(RaySurfaceHit hit, RgbReflectance reflectance,
        double maxRadius, int minimumNeighbors, Span<Neighbor> neighbors) =>
        _surfaces.TryGetValue(hit.Surface, out var surface)
            ? surface.EstimateRadiance(hit.Position, reflectance, maxRadius * maxRadius, minimumNeighbors, neighbors)
            : default;

    private sealed class SurfaceIndex
    {
        private static readonly IComparer<Photon>[] Comparers = [
            Comparer<Photon>.Create((a, b) => a.Position.X.CompareTo(b.Position.X)),
            Comparer<Photon>.Create((a, b) => a.Position.Y.CompareTo(b.Position.Y)),
            Comparer<Photon>.Create((a, b) => a.Position.Z.CompareTo(b.Position.Z))];

        private readonly List<Photon> _photons;
        private readonly byte[] _axes;

        public SurfaceIndex(List<Photon> photons, CancellationToken cancellation)
        {
            _photons = photons;
            _axes = new byte[photons.Count];
            Build(0, photons.Count, cancellation);
        }

        private void Build(int first, int end, CancellationToken cancellation)
        {
            if (end - first <= 1)
                return;

            cancellation.ThrowIfCancellationRequested();
            var min = _photons[first].Position;
            var max = min;
            for (var i = first + 1; i < end; i++)
            {
                var p = _photons[i].Position;
                min = new(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }

            var span = max - min;
            var axis = span.X >= span.Y && span.X >= span.Z ? 0 : span.Y >= span.Z ? 1 : 2;
            _photons.Sort(first, end - first, Comparers[axis]);
            var middle = first + (end - first) / 2;
            _axes[middle] = (byte)axis;
            Build(first, middle, cancellation);
            Build(middle + 1, end, cancellation);
        }

        public PhotonFlux EstimateRadiance(ScenePoint target, RgbReflectance reflectance, double radiusSquared,
            int minimumNeighbors, Span<Neighbor> neighbors)
        {
            if (_photons.Count < minimumNeighbors)
                return default;

            var count = 0;
            Search(0, _photons.Count, target, radiusSquared, neighbors, ref count);
            if (count < minimumNeighbors || neighbors[0].DistanceSquared <= 0)
                return default;

            var total = default(PhotonFlux);
            for (var i = 0; i < count; i++)
                total += _photons[neighbors[i].Index].Flux;

            return total.Through(reflectance) * (1 / (Math.PI * Math.PI * neighbors[0].DistanceSquared));
        }

        private void Search(int first, int end, ScenePoint target, double radiusSquared, Span<Neighbor> neighbors, ref int count)
        {
            if (first >= end)
                return;

            var middle = first + (end - first) / 2;
            var delta = target - _photons[middle].Position;
            var axis = _axes[middle];
            var offset = axis == 0 ? delta.X : axis == 1 ? delta.Y : delta.Z;
            var distanceSquared = delta.Dot(delta);
            if (distanceSquared <= radiusSquared)
                Include(neighbors, ref count, new(middle, distanceSquared));

            var left = offset < 0;
            Search(left ? first : middle + 1, left ? middle : end, target, radiusSquared, neighbors, ref count);
            var limit = count < neighbors.Length ? radiusSquared : neighbors[0].DistanceSquared;
            if (offset * offset <= limit)
                Search(left ? middle + 1 : first, left ? end : middle, target, radiusSquared, neighbors, ref count);
        }

        private static void Include(Span<Neighbor> heap, ref int count, Neighbor value)
        {
            if (count < heap.Length)
            {
                var index = count++;
                while (index > 0)
                {
                    var parent = (index - 1) / 2;
                    if (value.DistanceSquared <= heap[parent].DistanceSquared)
                        break;
                    heap[index] = heap[parent];
                    index = parent;
                }

                heap[index] = value;
            }
            else if (value.DistanceSquared < heap[0].DistanceSquared)
            {
                var index = 0;
                for (var child = index * 2 + 1; child < count; child = index * 2 + 1)
                {
                    if (child + 1 < count && heap[child + 1].DistanceSquared > heap[child].DistanceSquared)
                        child++;
                    if (value.DistanceSquared >= heap[child].DistanceSquared)
                        break;
                    heap[index] = heap[child];
                    index = child;
                }

                heap[index] = value;
            }
        }
    }
}
