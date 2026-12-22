using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using Vector2 = System.Numerics.Vector2;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class SceneView : Control
{
    private static readonly IBrush Panel = Brush.Parse("#101925");
    private static readonly IBrush Floor = Brush.Parse("#1B2938");
    private static readonly IBrush Wall = Brush.Parse("#233646");
    private static readonly IBrush Accent = Brush.Parse("#72E5CB");
    private static readonly IBrush White = Brush.Parse("#E6F1F5");
    private readonly Pen _edge = new(Brush.Parse("#567385"), 1);
    private readonly Pen _gridLine = new(Brush.Parse("#364B5B"), 1);
    private readonly Pen _stem = new(Brush.Parse("#8BAABB"), 1, DashStyle.Dash);
    private IPointer? _pointer;
    private Point _last;
    private Vector2 _dragOffset;
    private bool _dragLight;

    private readonly EditorWindow editor;
    private readonly bool orbitView;

    public SceneView(EditorWindow editor, bool orbitView)
    {
        this.editor = editor;
        this.orbitView = orbitView;
        if (orbitView)
            InitializeMaterialDrag();
        PointerTouchPadGestureMagnify += (_, e) =>
        {
            ZoomBy(1 + e.Delta.Y);
            e.Handled = true;
        };
    }

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        using var clip = context.PushClip(area);
        context.DrawRectangle(Panel, null, area);
        if (Bounds.Width < 1 || Bounds.Height < 1)
            return;

        if (editor.RoomOrNull is null)
        {
            if (!orbitView)
            {
                DrawUnderlay(context);
                DrawOutlineEditor(context);
                DrawSnapPreview(context);
            }

            return;
        }

        if (orbitView)
        {
            DrawOrbit(context);
            return;
        }

        var floor = RoomFace(0);
        context.DrawGeometry(Floor, _edge, floor);
        DrawFloorDetails(context, floor);
        DrawUnderlay(context);
        DrawPlanInterior(context);
        if (editor.InspectsIlluminance)
            DrawIlluminance(context);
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

        if (!editor.InspectsIlluminance)
            DrawIlluminance(context);
    }

    private void DrawLights(DrawingContext context)
    {
        foreach (var index in LightDrawOrder())
        {
            var light = DisplayedLight(index);
            var active = index == editor.Selected;
            var center = Marker(light);
            if (orbitView)
            {
                context.DrawLine(_stem, center, Project(light.Position.X, light.Position.Y, 0));
                if (active && editor.EditsLuminaires && editor.SelectedWireframe is { } wire)
                    DrawPhotometry(context, light, wire);
                DrawLightDirection(context, light, active);
            }

            context.DrawEllipse(Panel, new Pen(active ? Accent : White, active ? 2 : 1), center, 9, 9);
            context.DrawEllipse(active ? Accent : White, null, center, 3, 3);
            if (orbitView && active)
                DrawPlacementHandles(context, center);
        }
    }

    internal Luminaire DisplayedLight(int index)
    {
        var light = editor.Lights[index];
        if (orbitView && index == editor.Selected && _placementDrag?.Index == index && _placementPreview is { } placement)
            light = light with { Placement = placement };
        if (orbitView && index == editor.Selected && _positionDrag?.Index == index && _positionPreview is { } position)
            light = light with { Position = position };
        return light;
    }

    private void DrawPhotometry(DrawingContext context, Luminaire light, PhotometryWireframe wire)
    {
        var points = PhotometryPoints(light, wire);
        var pen = new Pen(Brush.Parse("#DDAF67"), 1);
        foreach (var (a, b) in wire.Edges)
            context.DrawLine(pen, points[a], points[b]);
    }

    internal Point[] PhotometryPoints(Luminaire light, PhotometryWireframe wire)
    {
        var origin = new ScenePoint(light.Position.X, light.Position.Y, light.Placement.HeightIn(editor.Room));
        return [.. wire.Vertices.Select((_, i) => wire.WorldVertex(i, light.Placement, origin, 80 / Scale)).Select(p => Project(p.X, p.Y, p.Z))];
    }

    private IEnumerable<int> LightDrawOrder() =>
        Enumerable.Range(0, editor.Lights.Count)
            .OrderBy(index => index == editor.Selected)
            .ThenBy(index => LightDepth(editor.Lights[index]));

    private double LightDepth(Luminaire light)
    {
        var depth = Depth(light.Position.X, light.Position.Y);
        return orbitView
            ? depth * Math.Cos(_elevation) + light.Placement.HeightIn(editor.Room) * Math.Sin(_elevation)
            : depth;
    }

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

    private Vector2 Unproject(Point point, double z)
    {
        var displacement = (point - Center) / Scale;
        var x = displacement.X;
        var y = displacement.Y;
        if (orbitView)
        {
            // Near the horizon, several points along the same depth axis project to nearly the same pixel.
            var depth = CanDragInDepth
                ? (y + (z - editor.Room.Height / 2) * Math.Cos(_elevation)) / Math.Sin(_elevation)
                : 0;
            x = Math.Cos(_angle) * displacement.X + Math.Sin(_angle) * depth;
            y = -Math.Sin(_angle) * displacement.X + Math.Cos(_angle) * depth;
        }

        return new Vector2((float)(x + MidX), (float)(y + MidY));
    }

    internal Point Marker(Luminaire light) =>
        Project(light.Position.X, light.Position.Y, light.Placement.HeightIn(editor.Room));

    private (Vector Tip, Vector Mark) LightDirectionOffsets(Luminaire light)
    {
        var rotation = new LuminaireRotation(light.Placement);
        var (x, y, z) = rotation.Axis;
        var (acrossX, acrossY, acrossZ) = rotation.Across;
        var height = light.Placement.HeightIn(editor.Room);
        var origin = CameraOffset(light.Position.X, light.Position.Y, height);
        return (
            (CameraOffset(light.Position.X + x, light.Position.Y + y, height + z) - origin) * 32,
            (CameraOffset(light.Position.X + x + 0.4 * acrossX,
                light.Position.Y + y + 0.4 * acrossY, height + z + 0.4 * acrossZ) - origin) * 32);
    }

    private void DrawLightDirection(DrawingContext context, Luminaire light, bool active)
    {
        var center = Marker(light);
        var (tip, mark) = LightDirectionOffsets(light);
        var pen = new Pen(active ? Accent : White, active ? 2 : 1);
        context.DrawLine(pen, center, center + tip);
        context.DrawLine(pen, center + tip, center + mark);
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
        if (editor.ActiveCameraTool != CameraTool.Select)
        {
            BeginCameraGesture(e, point);
            return;
        }

        if (!orbitView && HandleOutlinePress(e, point))
            return;

        if (editor.RoomOrNull is null)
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

        if (!orbitView && !editor.EditsLuminaires && !editor.InspectsIlluminance)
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
        _pendingMapClick = editor.InspectsIlluminance;
        _pressedMap = _pendingMapClick ? editor.IlluminanceMap.Values : null;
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

    private bool IsSceneClick(Point point) => Point.Distance(point, _last) <= 4;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (e.Pointer != _pointer)
        {
            if (!orbitView && _pointer is null && editor.ActiveCameraTool == CameraTool.Select)
                UpdateSnapPreview(point);
            return;
        }

        if (_cameraGesture)
        {
            MoveCamera(point);
            return;
        }

        if (_placementDrag is not null)
        {
            UpdatePlacementDrag(point);
            return;
        }

        if (_positionDrag is not null)
        {
            UpdatePositionDrag(point);
            return;
        }

        if (MoveOutlineVertex(point) || (_pendingMaterialClick || _pendingMapClick) && IsSceneClick(point))
            return;
        _pendingMaterialClick = _pendingMapClick = false;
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

            editor.MoveSelected(position, snapToGrid: orbitView && CanDragInDepth);
        }

        _last = point;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer == _pointer &&
            e.InitialPressMouseButton == MouseButton.Left)
        {
            var point = e.GetPosition(this);
            if (_cameraGesture)
            {
                MoveCamera(point);
                e.Pointer.Capture(null);
                return;
            }

            if (_pendingMaterialClick)
            {
                if (IsSceneClick(point))
                    editor.SelectMaterialSurface(MaterialSurfaceAt(point));
            }
            else if (_pendingMapClick)
            {
                if (IsSceneClick(point))
                {
                    if (ReferenceEquals(_pressedMap, editor.IlluminanceMap.Values))
                        editor.SelectIlluminanceCell(IlluminanceAt(point));
                }
            }

            if (_placementDrag is not null)
            {
                UpdatePlacementDrag(point);
                FinishPlacementDrag(apply: true);
            }

            if (_positionDrag is not null)
            {
                UpdatePositionDrag(point);
                FinishPositionDrag(apply: true);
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
            _cameraGesture = false;
            _pendingMaterialClick = _pendingMapClick = false;
            _pressedMap = null;
            FinishPlacementDrag(apply: false);
            FinishPositionDrag(apply: false);
            if (_dragLight)
            {
                _dragLight = false;
                editor.EndLightGesture();
            }

            ClearSnapPreview();
            CancelVertexDrag();
        }
    }

    public void StopInteraction() => _pointer?.Capture(null);

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ClearSnapPreview();
    }
}
