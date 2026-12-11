using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class SceneView
{
    private static readonly IBrush Ceiling = Brush.Parse("#354B5D");
    private static readonly IBrush SelectedFace = Brush.Parse("#376D64");
    private static readonly IBrush SelectedFloorOverlay = Brush.Parse("#6072E5CB");
    private readonly Pen _selectedFaceEdge = new(Accent, 2);
    private bool _pendingMaterialClick;
    internal Guid? MaterialDragTarget { get; private set; }

    private void InitializeMaterialDrag()
    {
        DragDrop.SetAllowDrop(this, true);
        void UpdateTarget(object? sender, DragEventArgs args)
        {
            var drag = editor.ResolveMaterialDrag(args.DataTransfer);
            var target = editor.AcceptsMaterialDrag(drag) ? MaterialSurfaceAt(args.GetPosition(this)) : null;
            SetMaterialDragTarget(target);
            args.DragEffects = target is null ? DragDropEffects.None : DragDropEffects.Copy;
            args.Handled = true;
        }

        DragDrop.AddDragEnterHandler(this, UpdateTarget);
        DragDrop.AddDragOverHandler(this, UpdateTarget);
        DragDrop.AddDragLeaveHandler(this, (_, _) => ClearMaterialDragTarget());
        DragDrop.AddDropHandler(this, (_, args) =>
        {
            var drag = editor.ResolveMaterialDrag(args.DataTransfer);
            var target = editor.AcceptsMaterialDrag(drag) ? MaterialSurfaceAt(args.GetPosition(this)) : null;
            args.DragEffects = editor.DropMaterial(drag, target) ? DragDropEffects.Copy : DragDropEffects.None;
            ClearMaterialDragTarget();
            args.Handled = true;
        });
    }

    internal void ClearMaterialDragTarget() => SetMaterialDragTarget(null);

    private void SetMaterialDragTarget(Guid? target)
    {
        if (MaterialDragTarget == target)
            return;
        MaterialDragTarget = target;
        InvalidateVisual();
    }

    private delegate void VisitFace(Guid surface, StreamGeometry geometry, IBrush fill, Pen? edge);

    private StreamGeometry RoomFace(double height) =>
        Shape([.. editor.Room.Vertices.Select(point => At(point, height))]);

    private void DrawOrbit(DrawingContext context)
    {
        var selected = MaterialDragTarget ?? editor.SelectedMaterialSurface;
        VisitOrbitFaces(context, (surface, geometry, fill, edge) =>
        {
            var highlighted = surface == selected;
            context.DrawGeometry(highlighted ? SelectedFace : fill, highlighted && edge is not null ? _selectedFaceEdge : edge,
                geometry);
        });
    }

    internal Guid? MaterialSurfaceAt(Point point)
    {
        if (!new Rect(Bounds.Size).Contains(point))
            return null;

        Guid? hit = null;
        VisitOrbitFaces(null, (surface, geometry, _, _) =>
        {
            // Each later face covers all earlier faces at this point.
            if (geometry.FillContains(point))
                hit = surface;
        });
        return hit;
    }

    private void VisitOrbitFaces(DrawingContext? context, VisitFace visit)
    {
        void VisitFloor()
        {
            var floor = RoomFace(0);
            visit(PhysicalSurfaces.Floor, floor, Floor, _edge);
            if (context is not null)
            {
                DrawFloorDetails(context, floor);
                if (editor.Result is not null && (MaterialDragTarget ?? editor.SelectedMaterialSurface) == PhysicalSurfaces.Floor)
                    context.DrawGeometry(SelectedFloorOverlay, _selectedFaceEdge, floor);
            }
        }

        if (_elevation < -1e-12)
        {
            VisitFloor();
            visit(PhysicalSurfaces.Ceiling, RoomFace(editor.Room.Height), Ceiling, _edge);
        }

        for (var index = 0; index < editor.Room.Vertices.Count; index++)
            VisitRoomWall(context, visit, index);

        if (_elevation >= -1e-12)
            VisitFloor();

        VisitOrbitInterior(context, visit);
        if (context is not null)
        {
            if (editor.InspectsIlluminance)
                DrawIlluminance(context);
            DrawLights(context);
        }
    }
}
