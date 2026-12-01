namespace IlluminariumNG.Domain;

internal interface IRayVisibility : IDisposable
{
    bool IsBlocked(ScenePoint source, ScenePoint target);
}

internal readonly record struct ShadowQuad(ScenePoint A, ScenePoint B, ScenePoint C, ScenePoint D);

internal sealed class ShadowGeometry(Room room, IReadOnlyList<InteriorElement> elements,
    CancellationToken cancellation = default)
{
    public const double EndpointTolerance = 1e-6;
    private readonly BoxObstacle[] _boxes = [.. elements.OfType<BoxObstacle>()];
    private readonly (WallSpan Span, WallPanel Panel)[] _panels =
        [
            .. Enumerable.Range(0, room.Vertices.Count)
                .SelectMany(index =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    return InteriorGeometry.WallPanels(room, index, elements)
                        .Select(panel => (room.Wall(index), panel));
                }),
            .. elements.OfType<Partition>().SelectMany(partition =>
            {
                cancellation.ThrowIfCancellationRequested();
                return InteriorGeometry.SurfacePanels(partition.Span.Length, partition.Height, partition.Openings)
                    .Select(panel => (partition.Span, panel));
            }),
        ];

    public IEnumerable<ShadowQuad> Quads(CancellationToken cancellation = default)
    {
        foreach (var (span, panel) in _panels)
        {
            cancellation.ThrowIfCancellationRequested();
            var left = span.At(panel.Left);
            var right = span.At(panel.Right);
            yield return new(At(left, panel.Bottom), At(right, panel.Bottom),
                At(right, panel.Top), At(left, panel.Top));
        }

        foreach (var box in _boxes)
        {
            cancellation.ThrowIfCancellationRequested();
            var p = box.Footprint();
            yield return new(At(p[0], 0), At(p[1], 0), At(p[2], 0), At(p[3], 0));
            yield return new(At(p[0], box.Height), At(p[1], box.Height), At(p[2], box.Height), At(p[3], box.Height));
            for (var i = 0; i < p.Length; i++)
            {
                var next = p[(i + 1) % p.Length];
                yield return new(At(p[i], 0), At(next, 0), At(next, box.Height), At(p[i], box.Height));
            }
        }
    }

    // Triangle traversal omits coplanar rays and rays entirely inside a solid.
    public bool BlocksDegenerateSegment(ScenePoint source, ScenePoint target, double inset)
    {
        foreach (var (span, panel) in _panels)
        {
            var length = span.Length;
            var ux = (span.End.X - span.Start.X) / length;
            var uy = (span.End.Y - span.Start.Y) / length;
            var sx = source.X - span.Start.X;
            var sy = source.Y - span.Start.Y;
            var tx = target.X - span.Start.X;
            var ty = target.Y - span.Start.Y;
            const double planeTolerance = 1e-10;
            if (Math.Abs(sx * uy - sy * ux) > planeTolerance ||
                Math.Abs(tx * uy - ty * ux) > planeTolerance)
            {
                continue;
            }

            var near = inset;
            var far = 1 - inset;
            if (Clip(sx * ux + sy * uy, tx * ux + ty * uy, panel.Left, panel.Right, ref near, ref far) &&
                Clip(source.Z, target.Z, panel.Bottom, panel.Top, ref near, ref far))
            {
                return true;
            }
        }

        foreach (var box in _boxes)
        {
            var left = Math.Min(box.First.X, box.Opposite.X);
            var right = Math.Max(box.First.X, box.Opposite.X);
            var top = Math.Min(box.First.Y, box.Opposite.Y);
            var bottom = Math.Max(box.First.Y, box.Opposite.Y);
            bool Contains(ScenePoint point)
            {
                return point.X >= left && point.X <= right &&
                    point.Y >= top && point.Y <= bottom && point.Z >= 0 && point.Z <= box.Height;
            }

            if (!Contains(source) && !Contains(target) &&
                !(source.X == target.X && (source.X == left || source.X == right)) &&
                !(source.Y == target.Y && (source.Y == top || source.Y == bottom)) &&
                !(source.Z == target.Z && (source.Z == 0 || source.Z == box.Height)))
            {
                continue;
            }

            var near = inset;
            var far = 1 - inset;
            if (Clip(source.X, target.X, left, right, ref near, ref far) &&
                Clip(source.Y, target.Y, top, bottom, ref near, ref far) &&
                Clip(source.Z, target.Z, 0, box.Height, ref near, ref far))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Clip(double start, double end, double min, double max, ref double near, ref double far)
    {
        var delta = end - start;
        if (delta == 0)
            return start >= min && start <= max;

        var a = (min - start) / delta;
        var b = (max - start) / delta;
        near = Math.Max(near, Math.Min(a, b));
        far = Math.Min(far, Math.Max(a, b));
        return near <= far;
    }

    private static ScenePoint At(RoomPoint point, double z) => new(point.X, point.Y, z);
}
