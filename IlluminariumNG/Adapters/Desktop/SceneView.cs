using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using Vector2 = System.Numerics.Vector2;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class SceneView(EditorWindow editor, bool orbitView) : Control
{
    private static readonly IBrush Panel = Brush.Parse("#101925");
    private static readonly IBrush Floor = Brush.Parse("#1B2938");
    private static readonly IBrush Wall = Brush.Parse("#233646");
    private static readonly IBrush Accent = Brush.Parse("#72E5CB");
    private static readonly IBrush White = Brush.Parse("#E6F1F5");
    private readonly Pen _edge = new(Brush.Parse("#567385"), 1);
    private readonly Pen _gridLine = new(Brush.Parse("#364B5B"), 1);
    private readonly Pen _stem = new(Brush.Parse("#8BAABB"), 1, DashStyle.Dash);
    private static readonly IBrush[] Heat =
    [
        Brush.Parse("#303F79"), Brush.Parse("#325B91"), Brush.Parse("#317A9B"),
        Brush.Parse("#2B969B"), Brush.Parse("#41AB8C"), Brush.Parse("#80BE78"),
        Brush.Parse("#CFCC72"), Brush.Parse("#F6DC82")
    ];

    private double _angle = -0.63;
    private double _zoom = 1;
    private IPointer? _pointer;
    private Point _last;
    private Vector2 _dragOffset;
    private bool _dragLight;

    private void DrawIlluminance(DrawingContext context, CalculationGrid grid, double[,] result)
    {
        Point ProjectCell(double column, double row)
        {
            var point = grid.At(column, row);
            return Project(point.X, point.Y, orbitView ? point.Z : 0);
        }

        for (var y = 0; y < grid.Rows; y++)
        {
            for (var x = 0; x < grid.Columns; x++)
            {
                if (double.IsNaN(result[x, y]))
                    continue;
                var band = (int)Math.Clamp(result[x, y] / 50, 0, Heat.Length - 1);
                Polygon(context, Heat[band], null, ProjectCell(x, y), ProjectCell(x + 1, y),
                    ProjectCell(x + 1, y + 1), ProjectCell(x, y + 1));
            }
        }
    }

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        using var clip = context.PushClip(area);
        context.DrawRectangle(Panel, null, area);
        if (Bounds.Width < 1 || Bounds.Height < 1)
            return;

        if (orbitView)
        {
            DrawOrbit(context);
            return;
        }

        var floor = RoomFace(0);
        context.DrawGeometry(Floor, _edge, floor);
        DrawFloorDetails(context, floor);
        DrawPlanInterior(context);
        DrawOutlineEditor(context);
        DrawLights(context);
        DrawSnapPreview(context);
    }

    private void DrawFloorDetails(DrawingContext context, StreamGeometry floor)
    {
        var room = editor.Room;
        using (context.PushGeometryClip(floor))
        {
            var step = !orbitView && editor.SnapGrid && Scale * PlanSnap.GridStep >= 8 ? PlanSnap.GridStep : 1;
            var firstX = Math.Ceiling(room.MinX / step) * step;
            var firstY = Math.Ceiling(room.MinY / step) * step;
            for (var i = 0; i < 200 && firstX + i * step < room.MinX + room.Width; i++)
            {
                var x = firstX + i * step;
                context.DrawLine(_gridLine, Project(x, room.MinY), Project(x, room.MinY + room.Depth));
            }

            for (var i = 0; i < 200 && firstY + i * step < room.MinY + room.Depth; i++)
            {
                var y = firstY + i * step;
                context.DrawLine(_gridLine, Project(room.MinX, y), Project(room.MinX + room.Width, y));
            }
        }

        if (editor.Result is { } result && editor.ResultGrid is { } grid && (orbitView || !grid.IsVertical))
        {
            if (grid.IsVertical)
            {
                DrawIlluminance(context, grid, result);
            }
            else
            {
                var height = orbitView ? grid.Origin.Z : 0;
                using var mapClip = context.PushGeometryClip(RoomFace(height));
                DrawIlluminance(context, grid, result);
            }
        }
    }

    private void DrawLights(DrawingContext context)
    {
        foreach (var index in LightDrawOrder())
        {
            var light = editor.Lights[index];
            var active = index == editor.Selected;
            if (orbitView && active && _placementDrag?.Index == index && _placementPreview is { } preview)
                light = light with { Placement = preview };
            var center = Marker(light);
            if (orbitView)
            {
                context.DrawLine(_stem, center, Project(light.Position.X, light.Position.Y, 0));
                DrawLightDirection(context, light, active);
            }

            context.DrawEllipse(Panel, new Pen(active ? Accent : White, active ? 2 : 1), center, 9, 9);
            context.DrawEllipse(active ? Accent : White, null, center, 3, 3);
            if (orbitView && active)
                DrawPlacementHandles(context, center);
        }
    }

    private IEnumerable<int> LightDrawOrder() =>
        Enumerable.Range(0, editor.Lights.Count)
            .OrderBy(index => index == editor.Selected)
            .ThenBy(index => Depth(editor.Lights[index].Position.X, editor.Lights[index].Position.Y));

    private static void Polygon(DrawingContext context, IBrush? fill, Pen? pen, params Point[] points) =>
        context.DrawGeometry(fill, pen, Shape(points));

    private static StreamGeometry Shape(Point[] points)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(points[0], true);
            foreach (var point in points.Skip(1))
                path.LineTo(point);
            path.EndFigure(true);
        }

        return geometry;
    }

    private double Scale => Math.Max(1, Math.Min(
        (Bounds.Width - 46) / (orbitView ? Math.Sqrt(editor.Room.Width * editor.Room.Width +
            editor.Room.Depth * editor.Room.Depth) : editor.Room.Width),
        (Bounds.Height - 46) / (orbitView ? 0.52 * Math.Sqrt(editor.Room.Width * editor.Room.Width +
            editor.Room.Depth * editor.Room.Depth) + editor.Room.Height * 0.8 : editor.Room.Depth))) * _zoom;

    private double MidX => editor.Room.MinX + editor.Room.Width / 2;
    private double MidY => editor.Room.MinY + editor.Room.Depth / 2;

    private Point Center => new(Bounds.Width / 2, Bounds.Height / 2 + (orbitView ? Scale * editor.Room.Height * 0.4 : 0));

    private double Depth(double x, double y) =>
        Math.Sin(_angle) * (x - MidX) + Math.Cos(_angle) * (y - MidY);

    internal Point Project(double x, double y, double z = 0)
    {
        if (!orbitView)
            return Center + new Vector(x - MidX, y - MidY) * Scale;

        var across = Math.Cos(_angle) * (x - MidX) -
            Math.Sin(_angle) * (y - MidY);
        return Center + new Vector(across, Depth(x, y) * 0.52 - z * 0.8) * Scale;
    }

    private Vector2 Unproject(Point point, double z)
    {
        var displacement = (point - Center) / Scale;
        var x = displacement.X;
        var y = displacement.Y;
        if (orbitView)
        {
            var depth = (y + z * 0.8) / 0.52;
            x = Math.Cos(_angle) * displacement.X + Math.Sin(_angle) * depth;
            y = -Math.Sin(_angle) * displacement.X + Math.Cos(_angle) * depth;
        }

        return new Vector2((float)(x + MidX), (float)(y + MidY));
    }

    internal Point Marker(Luminaire light) =>
        Project(light.Position.X, light.Position.Y, light.Placement.HeightIn(editor.Room));

    private void DrawLightDirection(DrawingContext context, Luminaire light, bool active)
    {
        var rotation = new LuminaireRotation(light.Placement);
        var (x, y, z) = rotation.Axis;
        var (acrossX, acrossY, acrossZ) = rotation.Across;
        var height = light.Placement.HeightIn(editor.Room);
        var length = 32 / Scale;
        var tip = Project(light.Position.X + x * length, light.Position.Y + y * length, height + z * length);
        var mark = Project(light.Position.X + (x + 0.4 * acrossX) * length,
            light.Position.Y + (y + 0.4 * acrossY) * length, height + (z + 0.4 * acrossZ) * length);
        var pen = new Pen(active ? Accent : White, active ? 2 : 1);
        context.DrawLine(pen, Marker(light), tip);
        context.DrawLine(pen, tip, mark);
    }

    private CatalogModel? _placingModel;

    public void BeginLightPlacement(CatalogModel model)
    {
        StopInteraction();
        CancelOutline();
        CancelInterior();
        _placingModel = model;
        editor.RefreshUndo();
    }

    public void CancelLightPlacement()
    {
        _placingModel = null;
        ClearSnapPreview();
        editor.RefreshUndo();
    }

    protected override async void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_pointer != null)
            return;

        var point = e.GetPosition(this);
        if (!orbitView && HandleOutlinePress(e, point))
            return;

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (!orbitView && _placingModel is { } model)
        {
            var position = SnapPoint(OutlinePoint(point));
            editor.PlaceCatalogModel(model, new Vector2((float)position.X, (float)position.Y));
            e.Handled = true;
            return;
        }

        if (!orbitView && _interiorTool is not null)
        {
            e.Handled = true;
            await PlaceInterior(point);
            return;
        }

        if (!orbitView && !editor.EditsLuminaires)
        {
            if (editor.EditsGeometry)
                editor.SelectInterior(InteriorHit(point));
            e.Handled = true;
            return;
        }

        var hit = -1;
        if (editor.EditsLuminaires)
        {
            if (orbitView && BeginPlacementDrag(e, point))
                return;

            hit = LightDrawOrder().Reverse()
                .FirstOrDefault(index => WithinMarker(Marker(editor.Lights[index]), point), -1);
            if (hit < 0 && !orbitView)
            {
                editor.Select(-1);
                return;
            }
        }

        _dragLight = hit >= 0;
        if (_dragLight)
        {
            editor.BeginLightGesture();
            editor.Select(hit);
            _dragOffset = editor.Lights[hit].Position - Unproject(point, editor.Lights[hit].Placement.HeightIn(editor.Room));
        }

        _pendingMaterialClick = orbitView && editor.EditsMaterials;
        _last = point;
        _pointer = e.Pointer;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private static bool WithinMarker(Point marker, Point pointer)
    {
        var dx = marker.X - pointer.X;
        var dy = marker.Y - pointer.Y;
        return dx * dx + dy * dy <= 13 * 13;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (e.Pointer != _pointer)
        {
            if (!orbitView && _pointer is null)
                UpdateSnapPreview(point);
            return;
        }

        if (_placementDrag is not null)
        {
            UpdatePlacementDrag(point);
            return;
        }

        if (MoveOutlineVertex(point) || _pendingMaterialClick && IsMaterialClick(point))
            return;
        _pendingMaterialClick = false;
        if (_dragLight)
        {
            if (editor.Selected < 0)
                return;
            var height = editor.Lights[editor.Selected].Placement.HeightIn(editor.Room);
            var position = Unproject(point, height) + _dragOffset;
            if (!orbitView)
            {
                var snapped = SnapPoint(new RoomPoint(position.X, position.Y));
                if (SnappingEnabled)
                    PreviewSnap(snapped);
                position = new Vector2((float)snapped.X, (float)snapped.Y);
            }

            editor.MoveSelected(position, snapToGrid: orbitView);
        }
        else
        {
            RotateCamera(point);
        }

        _last = point;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer == _pointer &&
            e.InitialPressMouseButton == MouseButton.Left)
        {
            if (_pendingMaterialClick)
            {
                var point = e.GetPosition(this);
                if (IsMaterialClick(point))
                    editor.SelectMaterialSurface(MaterialSurfaceAt(point));
                else
                    RotateCamera(point);
            }

            if (_placementDrag is not null)
            {
                UpdatePlacementDrag(e.GetPosition(this));
                FinishPlacementDrag(apply: true);
            }

            CommitOutlineVertex();
            e.Pointer.Capture(null);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (e.Pointer == _pointer)
        {
            _pointer = null;
            _pendingMaterialClick = false;
            FinishPlacementDrag(apply: false);
            if (_dragLight)
            {
                _dragLight = false;
                editor.EndLightGesture();
            }

            ClearSnapPreview();
            CancelVertexDrag();
        }
    }

    private void RotateCamera(Point point)
    {
        _angle += (point.X - _last.X) * 0.013;
        InvalidateVisual();
    }

    public void StopInteraction() => _pointer?.Capture(null);

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ClearSnapPreview();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_placementDrag is not null)
        {
            e.Handled = true;
            return;
        }

        _zoom = Math.Clamp(_zoom * Math.Pow(1.15, e.Delta.Y), 0.55, 2.5);
        InvalidateVisual();
        e.Handled = true;
    }
}
