using System.Collections.Immutable;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

// A transformed circular arc is represented by two independent axes so that
// non-uniformly scaled block inserts retain their original geometry.
internal abstract record UnderlayPrimitive;
internal sealed record UnderlayLine(RoomPoint Start, RoomPoint End) : UnderlayPrimitive;
internal sealed record UnderlayArc(RoomPoint Center, RoomPoint AxisX, RoomPoint AxisY,
    double StartAngle, double SweepAngle) : UnderlayPrimitive;

internal enum UnderlayUnits { Millimeters, Centimeters, Meters }

internal sealed record UnderlayDrawing(ImmutableArray<UnderlayPrimitive> Primitives,
    UnderlayUnits? SuggestedUnits, ImmutableArray<string> Warnings);

internal sealed record PlanUnderlay(ImmutableArray<UnderlayPrimitive> Primitives,
    double OffsetX = 0, double OffsetY = 0, double Rotation = 0, bool Visible = true)
{
    public static PlanUnderlay FromDrawing(UnderlayDrawing drawing, UnderlayUnits units)
    {
        var scale = units switch
        {
            UnderlayUnits.Millimeters => 0.001,
            UnderlayUnits.Centimeters => 0.01,
            UnderlayUnits.Meters => 1.0,
            _ => throw new ArgumentOutOfRangeException(nameof(units))
        };
        RoomPoint Scale(RoomPoint point)
        {
            return new(point.X * scale, point.Y * scale);
        }

        return new([.. drawing.Primitives.Select(item => item switch
        {
            UnderlayLine line => (UnderlayPrimitive)new UnderlayLine(Scale(line.Start), Scale(line.End)),
            UnderlayArc arc => new UnderlayArc(Scale(arc.Center), Scale(arc.AxisX), Scale(arc.AxisY), arc.StartAngle, arc.SweepAngle),
            _ => throw new ArgumentException("Неизвестный элемент подложки.")
        })]);
    }

    public RoomPoint Transform(RoomPoint point)
    {
        var angle = Rotation * Math.PI / 180;
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        return new(point.X * cos - point.Y * sin + OffsetX, point.X * sin + point.Y * cos + OffsetY);
    }
}

internal interface IPlanUnderlayReader
{
    Task<UnderlayDrawing> ReadAsync(Stream stream, CancellationToken cancellation = default);
}
