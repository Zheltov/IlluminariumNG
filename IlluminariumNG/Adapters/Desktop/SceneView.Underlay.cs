using Avalonia.Media;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class SceneView
{
    internal static IEnumerable<RoomPoint> UnderlayPoints(UnderlayPrimitive item)
    {
        if (item is UnderlayLine line)
        {
            yield return line.Start;
            yield return line.End;
        }
        else if (item is UnderlayArc arc)
        {
            var bound = double.Hypot(arc.AxisX.X, arc.AxisX.Y) + double.Hypot(arc.AxisY.X, arc.AxisY.Y);
            var step = bound > 0 ? Math.Sqrt(8 * 0.001 / bound) : 1;
            var segments = Math.Max(1, (int)Math.Ceiling(Math.Abs(arc.SweepAngle) / step));
            for (var i = 0; i <= segments; i++)
            {
                var angle = arc.StartAngle + arc.SweepAngle * i / segments;
                yield return new(arc.Center.X + Math.Cos(angle) * arc.AxisX.X + Math.Sin(angle) * arc.AxisY.X,
                    arc.Center.Y + Math.Cos(angle) * arc.AxisX.Y + Math.Sin(angle) * arc.AxisY.Y);
            }
        }
    }

    private void DrawUnderlay(DrawingContext context)
    {
        if (editor.Underlay is not { Visible: true } underlay)
            return;
        var pen = new Pen(Brush.Parse("#99B2BE"), 1);
        foreach (var primitive in underlay.Primitives)
        {
            Avalonia.Point? previous = null;
            foreach (var point in UnderlayPoints(primitive))
            {
                var world = underlay.Transform(point);
                var projected = Project(world.X, world.Y);
                if (previous is { } start)
                    context.DrawLine(pen, start, projected);
                previous = projected;
            }
        }
    }

    private IEnumerable<FitAnchor> UnderlayAnchors()
    {
        if (editor.Underlay is not { Visible: true } underlay)
            yield break;
        foreach (var primitive in underlay.Primitives)
        {
            foreach (var point in UnderlayPoints(primitive))
            {
                var world = underlay.Transform(point);
                yield return new(CameraOffset(world.X, world.Y, 0), 1);
            }
        }
    }
}
