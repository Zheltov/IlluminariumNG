using System.Collections.Immutable;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Types.Units;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Files;

internal sealed class DxfPlanUnderlayReader(int maxFileBytes = DxfPlanUnderlayReader.MaxFileBytes,
    int maxDepth = DxfPlanUnderlayReader.MaxDepth, int maxPrimitives = DxfPlanUnderlayReader.MaxPrimitives) : IPlanUnderlayReader
{
    internal const int MaxFileBytes = 50 * 1024 * 1024;
    internal const int MaxDepth = 32;
    internal const int MaxPrimitives = 1_000_000;

    public async Task<UnderlayDrawing> ReadAsync(Stream stream, CancellationToken cancellation = default)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int count;
        while ((count = await stream.ReadAsync(chunk, cancellation)) != 0)
        {
            if (buffer.Length + count > maxFileBytes)
                throw new FormatException("Размер DXF превышает 50 МиБ.");
            buffer.Write(chunk, 0, count);
        }

        buffer.Position = 0;
        var warnings = new HashSet<string>();
        ACadSharp.CadDocument doc;
        try
        {
            doc = DxfReader.Read(buffer, (_, e) =>
            {
                if (e.NotificationType != NotificationType.None || e.Message.Contains("Unhandled dxf code"))
                    warnings.Add(e.Message);
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new FormatException("Не удалось прочитать DXF.", ex);
        }

        var primitives = ImmutableArray.CreateBuilder<UnderlayPrimitive>();
        var active = new HashSet<ACadSharp.Tables.BlockRecord>();
        void Add(UnderlayPrimitive primitive)
        {
            if (primitives.Count >= maxPrimitives)
                throw new FormatException("Число элементов подложки превышает допустимый предел.");
            static bool Finite(RoomPoint point)
            {
                return double.IsFinite(point.X) && double.IsFinite(point.Y);
            }

            var valid = primitive switch
            {
                UnderlayLine line => Finite(line.Start) && Finite(line.End),
                UnderlayArc arc => Finite(arc.Center) && Finite(arc.AxisX) && Finite(arc.AxisY) &&
                    double.IsFinite(arc.StartAngle) && double.IsFinite(arc.SweepAngle),
                _ => false
            };
            if (!valid)
                throw new FormatException("DXF содержит недопустимые координаты подложки.");
            primitives.Add(primitive);
        }

        void Segment(RoomPoint a, RoomPoint b, double bulge, Transform transform)
        {
            if (bulge == 0)
            {
                Add(new UnderlayLine(transform.Point(a), transform.Point(b)));
                return;
            }

            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var center = new RoomPoint((a.X + b.X) / 2 - dy * (1 - bulge * bulge) / (4 * bulge),
                (a.Y + b.Y) / 2 + dx * (1 - bulge * bulge) / (4 * bulge));
            var radius = double.Hypot(a.X - center.X, a.Y - center.Y);
            Add(new UnderlayArc(transform.Point(center), transform.Vector(new(radius, 0)),
                transform.Vector(new(0, radius)), Math.Atan2(a.Y - center.Y, a.X - center.X), 4 * Math.Atan(bulge)));
        }

        void Visit(Entity entity, Transform transform, int depth)
        {
            cancellation.ThrowIfCancellationRequested();
            if (entity.IsInvisible || entity.Layer is { IsOn: false } ||
                entity.Layer is { } layer && (layer.Flags & ACadSharp.Tables.LayerFlags.Frozen) != 0)
            {
                return;
            }

            switch (entity)
            {
                case Line line when line.StartPoint.Z == line.EndPoint.Z:
                    Segment(new(line.StartPoint.X, line.StartPoint.Y), new(line.EndPoint.X, line.EndPoint.Y), 0, transform);
                    break;
                case LwPolyline poly when poly.Normal.X == 0 && poly.Normal.Y == 0 && poly.Normal.Z == 1:
                    for (var i = 0; i < poly.Vertices.Count - (poly.IsClosed ? 0 : 1); i++)
                    {
                        var a = poly.Vertices[i];
                        var b = poly.Vertices[(i + 1) % poly.Vertices.Count];
                        Segment(new(a.Location.X, a.Location.Y), new(b.Location.X, b.Location.Y), a.Bulge, transform);
                    }

                    break;
                case Polyline2D poly when poly.Normal.X == 0 && poly.Normal.Y == 0 && poly.Normal.Z == 1:
                    var vertices = poly.Vertices.ToArray();
                    for (var i = 0; i < vertices.Length - (poly.IsClosed ? 0 : 1); i++)
                    {
                        var a = vertices[i];
                        var b = vertices[(i + 1) % vertices.Length];
                        Segment(new(a.Location.X, a.Location.Y), new(b.Location.X, b.Location.Y), a.Bulge, transform);
                    }

                    break;
                case Insert insert when entity.GetType() == typeof(Insert):
                    if (depth >= maxDepth)
                        throw new FormatException("Превышена допустимая глубина вложенных блоков.");
                    if (insert.Block is null || !string.IsNullOrEmpty(insert.Block.BlockEntity.XRefPath) ||
                        insert.Normal.X != 0 || insert.Normal.Y != 0 || insert.Normal.Z != 1 || insert.IsMultiple)
                    {
                        warnings.Add("Пропущена неподдерживаемая или внешняя вставка блока.");
                        break;
                    }

                    if (!active.Add(insert.Block))
                    {
                        warnings.Add("Пропущена циклическая ссылка блока.");
                        break;
                    }

                    var origin = insert.Block.BlockEntity.BasePoint;
                    var next = transform.Compose(Transform.Insert(insert.InsertPoint.X, insert.InsertPoint.Y,
                        insert.XScale, insert.YScale, insert.Rotation, origin.X, origin.Y));
                    foreach (var child in insert.Block.Entities)
                        Visit(child, next, depth + 1);
                    active.Remove(insert.Block);
                    break;
                default:
                    warnings.Add($"Пропущен объект {entity.ObjectName}.");
                    break;
            }
        }

        foreach (var entity in doc.Entities)
            Visit(entity, Transform.Identity, 0);
        if (primitives.Count == 0)
            throw new FormatException("DXF не содержит поддерживаемой геометрии.");
#pragma warning disable IDE0072 // Unsupported units require an explicit user selection.
        UnderlayUnits? units = doc.Header.InsUnits switch
        {
            UnitsType.Millimeters => UnderlayUnits.Millimeters,
            UnitsType.Centimeters => UnderlayUnits.Centimeters,
            UnitsType.Meters => UnderlayUnits.Meters,
            _ => null
        };
#pragma warning restore IDE0072
        return new(primitives.ToImmutable(), units, [.. warnings.Order()]);
    }

    private readonly record struct Transform(double A, double B, double C, double D, double X, double Y)
    {
        public static Transform Identity => new(1, 0, 0, 1, 0, 0);
        public RoomPoint Point(RoomPoint p) => new(A * p.X + C * p.Y + X, B * p.X + D * p.Y + Y);
        public RoomPoint Vector(RoomPoint p) => new(A * p.X + C * p.Y, B * p.X + D * p.Y);
        public Transform Compose(Transform t) => new(A * t.A + C * t.B, B * t.A + D * t.B,
            A * t.C + C * t.D, B * t.C + D * t.D, A * t.X + C * t.Y + X, B * t.X + D * t.Y + Y);
        public static Transform Insert(double x, double y, double sx, double sy, double angle, double bx, double by)
        {
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);
            var a = cos * sx;
            var b = sin * sx;
            var c = -sin * sy;
            var d = cos * sy;
            return new(a, b, c, d, x - a * bx - c * by, y - b * bx - d * by);
        }
    }
}
