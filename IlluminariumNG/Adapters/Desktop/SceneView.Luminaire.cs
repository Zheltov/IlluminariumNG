using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using IlluminariumNG.Domain;
using Vector2 = System.Numerics.Vector2;

namespace IlluminariumNG.Adapters.Desktop;

internal enum LuminaireHandle { Height, Azimuth, Tilt, Roll }

internal sealed partial class SceneView
{
    private static readonly (LuminaireHandle Handle, string Label, IBrush Brush)[] Handles =
    [
        (LuminaireHandle.Height, "В", Brush.Parse("#77E9C7")),
        (LuminaireHandle.Azimuth, "А", Brush.Parse("#87C6FF")),
        (LuminaireHandle.Tilt, "Н", Brush.Parse("#FFD482")),
        (LuminaireHandle.Roll, "К", Brush.Parse("#E8A5F3"))
    ];
    private (int Index, LuminaireHandle Handle, Point Start, LuminairePlacement Original, Vector Motion)? _placementDrag;
    private LuminairePlacement? _placementPreview;
    private (int Index, Point Start, Vector2 Original, double Height)? _positionDrag;
    private Vector2? _positionPreview;
    public LuminairePlacement? PlacementPreview => _placementDrag?.Index == editor.Selected ? _placementPreview : null;

    internal Point HandleCenter(Point origin, LuminaireHandle handle)
    {
        const double spacing = 28;
        var left = Math.Clamp(origin.X - 1.5 * spacing, 14, Math.Max(14, Bounds.Width - 14 - 3 * spacing));
        var top = origin.Y < 60 ? origin.Y + 44 : origin.Y - 44;
        return new Point(left + (int)handle * spacing, Math.Clamp(top, 14, Math.Max(14, Bounds.Height - 14)));
    }

    private void DrawPlacementHandles(DrawingContext context, Point origin)
    {
        var xy = PositionHandleCenter(origin);
        context.DrawLine(new Pen(Accent, 1), origin, xy);
        context.DrawEllipse(Panel, new Pen(Accent, 1), xy, 12, 12);
        context.DrawText(new FormattedText("XY", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface.Default, 10, Accent), xy - new Vector(8, 6));
        var light = editor.Lights[editor.Selected];
        if (_placementPreview is { } preview)
            light = light with { Placement = preview };
        if (_positionPreview is { } position)
            light = light with { Position = position };
        var arc = TiltArc(light);
        for (var i = 1; i < arc.Length; i++)
            context.DrawLine(new Pen(Brush.Parse("#FFD482"), 2), arc[i - 1], arc[i]);
        foreach (var (handle, label, brush) in Handles)
        {
            var point = HandleCenter(origin, handle);
            var active = _placementDrag?.Handle == handle;
            var pen = new Pen(brush, active ? 2 : 1);
            context.DrawLine(pen, origin, point);
            context.DrawEllipse(Panel, pen, point, 11, 11);
            var text = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                Typeface.Default, 12, brush);
            context.DrawText(text, new Point(point.X - text.Width / 2, point.Y - text.Height / 2));
        }
    }

    internal static Point PositionHandleCenter(Point origin) => origin + new Vector(0, 28);

    internal Point[] TiltArc(Luminaire light)
    {
        const int segments = 24;
        var result = new Point[segments + 1];
        var height = light.Placement.HeightIn(editor.Room);
        for (var i = 0; i <= segments; i++)
        {
            var placement = light.Placement with { Tilt = light.Placement.Tilt * i / segments };
            var (x, y, z) = new LuminaireRotation(placement).Axis;
            var radius = 42 / Scale;
            result[i] = Project(light.Position.X + x * radius, light.Position.Y + y * radius, height + z * radius);
        }

        return result;
    }

    private bool BeginPlacementDrag(PointerPressedEventArgs e, Point point)
    {
        if (editor.Selected < 0)
            return false;

        var index = editor.Selected;
        var light = editor.Lights[index];
        var origin = Marker(light);
        if (Point.Distance(point, PositionHandleCenter(origin)) <= 12)
        {
            _positionDrag = (index, point, light.Position, light.Placement.HeightIn(editor.Room));
            _pointer = e.Pointer;
            e.Pointer.Capture(this);
            e.Handled = true;
            return true;
        }

        foreach (var (handle, _, _) in Handles)
        {
            if (((Vector)(point - HandleCenter(origin, handle))).Length > 12)
                continue;

            _placementDrag = (index, handle, point, light.Placement, HandleMotion(light, handle));
            _pointer = e.Pointer;
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
            return true;
        }

        var arc = TiltArc(light);
        if (arc.Any(p => Point.Distance(p, point) <= 8))
        {
            _placementDrag = (index, LuminaireHandle.Tilt, point, light.Placement, HandleMotion(light, LuminaireHandle.Tilt));
            _pointer = e.Pointer;
            e.Pointer.Capture(this);
            e.Handled = true;
            return true;
        }

        return false;
    }

    internal Vector HandleMotion(Luminaire light, LuminaireHandle handle)
    {
        var height = light.Placement.HeightIn(editor.Room);
        Point At((double X, double Y, double Z) vector, double scale)
        {
            return Project(light.Position.X + vector.X * scale, light.Position.Y + vector.Y * scale, height + vector.Z * scale);
        }

        var placement = light.Placement;
        LuminairePlacement next;
        switch (handle)
        {
            case LuminaireHandle.Height:
                return At((0, 0, 1), 1) - At((0, 0, 0), 1);
            case LuminaireHandle.Azimuth:
                next = placement with { Azimuth = placement.Azimuth + 1 };
                break;
            case LuminaireHandle.Tilt:
                next = placement with { Tilt = placement.Tilt + 1 };
                break;
            case LuminaireHandle.Roll:
            default:
                next = placement with { Roll = placement.Roll + 1 };
                break;
        }

        var currentRotation = new LuminaireRotation(placement);
        var nextRotation = new LuminaireRotation(next);
        var current = handle == LuminaireHandle.Tilt ? currentRotation.Axis : currentRotation.Across;
        var following = handle == LuminaireHandle.Tilt ? nextRotation.Axis : nextRotation.Across;
        var motion = (Vector)(At(following, 42 / Scale) - At(current, 42 / Scale));
        return motion.Length < 0.25 ? new Vector(0.65, 0) : motion;
    }

    internal static LuminairePlacement DragPlacement(LuminairePlacement original, LuminaireHandle handle,
        double delta, double ceiling)
    {
        if (delta == 0)
            return original;

        switch (handle)
        {
            case LuminaireHandle.Height:
                var start = original.Height ?? ceiling;
                var height = Math.Clamp(start + delta, Math.Min(start, 0.001), ceiling);
                return height == start ? original : original with { Height = height };
            case LuminaireHandle.Azimuth:
                return (original with { Azimuth = original.Azimuth + delta }).Normalize();
            case LuminaireHandle.Tilt:
                return (original with { Tilt = Math.Clamp(original.Tilt + delta, 0, 180) }).Normalize();
            case LuminaireHandle.Roll:
            default:
                return (original with { Roll = original.Roll + delta }).Normalize();
        }
    }

    private void UpdatePlacementDrag(Point point)
    {
        if (_placementDrag is not { } drag)
            return;

        var displacement = point - drag.Start;
        var delta = (displacement.X * drag.Motion.X + displacement.Y * drag.Motion.Y) /
            (drag.Motion.X * drag.Motion.X + drag.Motion.Y * drag.Motion.Y);
        _placementPreview = DragPlacement(drag.Original, drag.Handle, delta, editor.Room.Height);
        editor.RefreshPlacementFields(_placementPreview);
        InvalidateVisual();
    }

    private void UpdatePositionDrag(Point point)
    {
        if (_positionDrag is not { } drag || !CanDragInDepth)
            return;
        if (Point.Distance(point, drag.Start) < 0.001)
        {
            _positionPreview = drag.Original;
            editor.RefreshPlacementFields(positionPreview: drag.Original);
            InvalidateVisual();
            return;
        }

        var candidate = drag.Original + Unproject(point, drag.Height) - Unproject(drag.Start, drag.Height);
        var snapped = SnapPoint(new RoomPoint(candidate.X, candidate.Y));
        candidate = new Vector2((float)snapped.X, (float)snapped.Y);
        _positionPreview = candidate;
        editor.RefreshPlacementFields(positionPreview: candidate);
        InvalidateVisual();
    }

    private void FinishPositionDrag(bool apply)
    {
        if (_positionDrag is not { } drag)
            return;
        var preview = _positionPreview;
        _positionDrag = null;
        _positionPreview = null;
        if (apply && drag.Index == editor.Selected && preview is { } position)
            editor.MoveSelected(position, snapToGrid: false);
        editor.RefreshPlacementFields();
        InvalidateVisual();
    }

    private void FinishPlacementDrag(bool apply)
    {
        if (_placementDrag is not { } drag)
            return;

        var preview = _placementPreview;
        _placementDrag = null;
        _placementPreview = null;
        if (drag.Index == editor.Selected && apply && preview is { } placement && placement != drag.Original)
            editor.ApplyLightPlacement(placement);
        editor.RefreshPlacementFields();
        InvalidateVisual();
    }

    public bool CancelPlacementDrag()
    {
        if (_placementDrag is null && _positionDrag is null)
            return false;
        FinishPlacementDrag(apply: false);
        FinishPositionDrag(apply: false);
        StopInteraction();
        return true;
    }
}
