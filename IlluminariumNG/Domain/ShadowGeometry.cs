namespace IlluminariumNG.Domain;

internal interface IRayVisibility : IDisposable
{
    bool IsBlocked(ScenePoint source, ScenePoint target);
}

internal interface IRayIntersections
{
    RaySurfaceHit? Intersect(ScenePoint origin, ScenePoint direction);
}

internal readonly record struct RaySurface(Guid MaterialSurface, int Facet = 0, bool Back = false);
internal readonly record struct RaySurfaceHit(ScenePoint Position, ScenePoint Normal, RaySurface Surface);
internal readonly record struct ShadowQuad(ScenePoint A, ScenePoint B, ScenePoint C, ScenePoint D);
internal readonly record struct SceneTriangle(ScenePoint A, ScenePoint B, ScenePoint C,
    ScenePoint Normal, RaySurface Surface, bool DoubleSided = false);

internal sealed class ShadowGeometry(Room room, IReadOnlyList<InteriorElement> elements,
    CancellationToken cancellation = default)
{
    public const double EndpointTolerance = 1e-6;
    private readonly BoxObstacle[] _boxes = [.. elements.OfType<BoxObstacle>()];
    private readonly (WallSpan Span, WallPanel Panel, Guid Surface, int Winding)[] _panels =
        [
            .. Enumerable.Range(0, room.Vertices.Count)
                .SelectMany(index =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    return InteriorGeometry.WallPanels(room, index, elements)
                        .Select(panel => (room.Wall(index), panel, room.WallIds[index], room.Winding));
                }),
            .. elements.OfType<Partition>().SelectMany(partition =>
            {
                cancellation.ThrowIfCancellationRequested();
                return InteriorGeometry.SurfacePanels(partition.Span.Length, partition.Height, partition.Openings)
                    .Select(panel => (partition.Span, panel, partition.SurfaceId, 0));
            }),
        ];

    public IEnumerable<ShadowQuad> Quads(CancellationToken cancellation = default) =>
        Faces(cancellation).Select(face => face.Quad);

    public IEnumerable<SceneTriangle> BarrierTriangles(CancellationToken cancellation)
    {
        foreach (var (quad, normal, surface, doubleSided) in Faces(cancellation))
        {
            yield return new(quad.A, quad.B, quad.C, normal, surface, doubleSided);
            yield return new(quad.A, quad.C, quad.D, normal, surface, doubleSided);
        }
    }

    public IEnumerable<SceneTriangle> HorizontalTriangles(CancellationToken cancellation)
    {
        foreach (var (a, b, c) in room.Triangulate(cancellation))
        {
            yield return new(At(a, 0), At(b, 0), At(c, 0), new(0, 0, 1), new(PhysicalSurfaces.Floor));
            yield return new(At(a, room.Height), At(c, room.Height), At(b, room.Height),
                new(0, 0, -1), new(PhysicalSurfaces.Ceiling));
        }
    }

    private IEnumerable<(ShadowQuad Quad, ScenePoint Normal, RaySurface Surface, bool DoubleSided)> Faces(
        CancellationToken cancellation)
    {
        foreach (var (span, panel, surface, winding) in _panels)
        {
            cancellation.ThrowIfCancellationRequested();
            var left = span.At(panel.Left);
            var right = span.At(panel.Right);
            yield return (new(At(left, panel.Bottom), At(right, panel.Bottom),
                At(right, panel.Top), At(left, panel.Top)), SideNormal(span, winding < 0 ? -1 : 1),
                new(surface), winding == 0);
        }

        foreach (var box in _boxes)
        {
            cancellation.ThrowIfCancellationRequested();
            var p = box.Footprint();
            yield return (new(At(p[0], 0), At(p[1], 0), At(p[2], 0), At(p[3], 0)),
                new(0, 0, -1), new(box.SurfaceId, 0), false);
            yield return (new(At(p[0], box.Height), At(p[1], box.Height), At(p[2], box.Height), At(p[3], box.Height)),
                new(0, 0, 1), new(box.SurfaceId, 1), false);
            for (var i = 0; i < p.Length; i++)
            {
                var next = p[(i + 1) % p.Length];
                yield return (new(At(p[i], 0), At(next, 0), At(next, box.Height), At(p[i], box.Height)),
                    SideNormal(new(p[i], next), -1), new(box.SurfaceId, i + 2), false);
            }
        }
    }

    // Triangle traversal omits coplanar rays and rays entirely inside a solid.
    public bool BlocksDegenerateSegment(ScenePoint source, ScenePoint target, double inset)
    {
        foreach (var (span, panel, _, _) in _panels)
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

    private static ScenePoint SideNormal(WallSpan span, int sign) =>
        new ScenePoint(span.Start.Y - span.End.Y, span.End.X - span.Start.X, 0) * (sign / span.Length);
}
