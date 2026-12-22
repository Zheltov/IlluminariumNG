using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class SceneView
{
    private const double OrbitSpeed = 0.013;
    private const double FitMargin = 14;
    private const double MaximumElevation = 4 * Math.PI / 9;
    private const double MinimumDepthDragElevation = Math.PI / 18;
    private readonly record struct FitAnchor(Vector Offset, double Padding, Vector PixelOffset = default);

    private double _angle = -0.63;
    private double _elevation = Math.Atan2(0.52, 0.8);
    private double _zoom = 1;
    private double? _fittedScale;
    private Vector _pan;
    private bool _cameraGesture;
    private bool _fitPending;

    private bool CanDragInDepth => Math.Abs(_elevation) >= MinimumDepthDragElevation;
    private double Scale => (_fittedScale ?? InitialScale) * _zoom;
    private double InitialScale
    {
        get
        {
            var room = editor.RoomOrNull;
            if (room is null)
                return 50;
            var diagonal = double.Hypot(room.Width, room.Depth);
            return Math.Max(1, Math.Min(
                (Bounds.Width - 46) / (orbitView ? diagonal : room.Width),
                (Bounds.Height - 46) / (orbitView ? diagonal * 0.52 + room.Height * 0.8 : room.Depth)));
        }
    }

    private double MidX => editor.RoomOrNull is { } room ? room.MinX + room.Width / 2 : 0;
    private double MidY => editor.RoomOrNull is { } room ? room.MinY + room.Depth / 2 : 0;
    private Point Center => new Point(Bounds.Width / 2, Bounds.Height / 2) + _pan;

    private double Depth(double x, double y) =>
        Math.Sin(_angle) * (x - MidX) + Math.Cos(_angle) * (y - MidY);

    private Vector CameraOffset(double x, double y, double z)
    {
        if (!orbitView)
            return new Vector(x - MidX, y - MidY);

        return new Vector(
            Math.Cos(_angle) * (x - MidX) - Math.Sin(_angle) * (y - MidY),
            Depth(x, y) * Math.Sin(_elevation) - (z - (editor.RoomOrNull?.Height ?? 0) / 2) * Math.Cos(_elevation));
    }

    internal Point Project(double x, double y, double z = 0) => Center + CameraOffset(x, y, z) * Scale;

    internal double PlanScale => Scale;

    internal void PreservePlanView(Point oldOrigin, double oldScale)
    {
        _fittedScale = oldScale / _zoom;
        _pan += oldOrigin - Project(0, 0);
        InvalidateVisual();
    }

    private void BeginCameraGesture(PointerPressedEventArgs e, Point point)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        _last = point;
        _cameraGesture = true;
        _pointer = e.Pointer;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void MoveCamera(Point point)
    {
        var delta = point - _last;
        _last = point;
        if (delta == default)
            return;

        if (editor.ActiveCameraTool == CameraTool.Pan)
        {
            _pan += delta;
        }
        else
        {
            var grid = editor.ResultGrid;
            var mapWasVisible = grid is not null && CanShowIlluminance(grid);
            _angle = Math.IEEERemainder(_angle + delta.X * OrbitSpeed, 2 * Math.PI);
            _elevation = Math.Clamp(_elevation + delta.Y * OrbitSpeed, -MaximumElevation, MaximumElevation);
            if (grid is not null && mapWasVisible != CanShowIlluminance(grid))
                editor.RefreshMapDetails();
        }

        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ZoomBy(Math.Pow(1.15, e.Delta.Y));
        e.Handled = true;
    }

    private void ZoomBy(double factor)
    {
        if (_pointer is not null || double.IsNaN(factor))
            return;

        var oldZoom = _zoom;
        _zoom = Math.Clamp(_zoom * factor, 0.55, 2.5);
        if (!orbitView)
            _pan *= _zoom / oldZoom;
        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_fitPending)
            FitScene();
    }

    public void FitScene() => Fit(false);

    public void FitUnderlay() => Fit(true);

    private void Fit(bool underlayOnly)
    {
        var available = Bounds.Size - new Size(2 * FitMargin, 2 * FitMargin);
        _fitPending = available.Width <= 0 || available.Height <= 0;
        if (_fitPending)
            return;

        StopInteraction();
        var anchors = (underlayOnly ? UnderlayAnchors() : FitAnchors()).ToArray();
        if (anchors.Length == 0)
            return;
        Rect Extents(double scale)
        {
            var bounds = AnchorBounds(anchors[0], scale);
            foreach (var anchor in anchors.AsSpan(1))
                bounds = bounds.Union(AnchorBounds(anchor, scale));
            return bounds;
        }

        var minimum = Extents(0);
        if (minimum.Width >= available.Width || minimum.Height >= available.Height)
        {
            _fitPending = true;
            return;
        }

        var unit = ExtentsWithoutPadding(anchors);
        var upper = Math.Min(available.Width / unit.Width, available.Height / unit.Height);
        if (!double.IsFinite(upper))
            upper = InitialScale;

        var lower = 0.0;
        for (var i = 0; i < 40; i++)
        {
            var scale = (lower + upper) / 2;
            var extent = Extents(scale);
            if (extent.Width <= available.Width && extent.Height <= available.Height)
                lower = scale;
            else
                upper = scale;
        }

        _fittedScale = lower > 0 ? lower : upper;
        _zoom = 1;
        var center = Extents(Scale).Center;
        _pan = new Vector(-center.X, -center.Y);
        InvalidateVisual();
    }

    private static Size ExtentsWithoutPadding(FitAnchor[] anchors) => new(
        anchors.Max(anchor => anchor.Offset.X) - anchors.Min(anchor => anchor.Offset.X),
        anchors.Max(anchor => anchor.Offset.Y) - anchors.Min(anchor => anchor.Offset.Y));

    private static Rect AnchorBounds(FitAnchor anchor, double scale)
    {
        var point = new Point() + anchor.Offset * scale + anchor.PixelOffset;
        var padding = new Vector(anchor.Padding, anchor.Padding);
        return new Rect(point - padding, point + padding);
    }

    private IEnumerable<FitAnchor> FitAnchors()
    {
        if (!orbitView)
        {
            foreach (var anchor in UnderlayAnchors())
                yield return anchor;
        }

        foreach (var vertex in editor.RoomOrNull?.Vertices ?? [])
        {
            yield return new(CameraOffset(vertex.X, vertex.Y, 0), 1);
            if (orbitView)
                yield return new(CameraOffset(vertex.X, vertex.Y, editor.Room.Height), 1);
        }

        foreach (var element in editor.InteriorElements)
        {
            var footprint = element switch
            {
                BoxObstacle box => box.Footprint(),
                Partition partition => [partition.Start, partition.End],
                _ => []
            };

            foreach (var point in footprint)
            {
                yield return new(CameraOffset(point.X, point.Y, 0), 3);
                if (orbitView && element is MaterialElement volume)
                    yield return new(CameraOffset(point.X, point.Y, volume.Height), 1);
            }
        }

        if (!orbitView && _outline is { } outline)
        {
            foreach (var vertex in outline)
                yield return new(CameraOffset(vertex.X, vertex.Y, 0), 6);
        }

        if (!orbitView && _firstInteriorPoint is { } first)
            yield return new(CameraOffset(first.X, first.Y, 0), 5);

        var map = editor.IlluminanceMap;
        if (map.Grid is { IsVertical: true } grid && map.Maximum is not null && CanShowIlluminance(grid))
        {
            foreach (var column in new[] { 0, grid.Columns })
            {
                foreach (var row in new[] { 0, grid.Rows })
                {
                    var point = grid.At(column, row);
                    yield return new(CameraOffset(point.X, point.Y, point.Z), 2);
                }
            }
        }

        foreach (var light in editor.Lights)
        {
            var height = light.Placement.HeightIn(editor.Room);
            var marker = CameraOffset(light.Position.X, light.Position.Y, height);
            yield return new(marker, 10);
            if (orbitView)
            {
                var (tip, mark) = LightDirectionOffsets(light);
                yield return new(marker, 1, tip);
                yield return new(marker, 1, mark);
                yield return new(CameraOffset(light.Position.X, light.Position.Y, 0), 1);
            }
        }
    }
}
