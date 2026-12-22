using System.Numerics;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed partial class EditorScene(Room room, IEnumerable<Luminaire> lights, IRayVisibilityFactory? visibilityFactory = null)
{
    private readonly List<Luminaire> _lights = [.. lights];
    private readonly Stack<SceneState> _undo = new();
    private SceneState? _gestureStart;
    private long _nextStateId;

    private sealed record SceneState(Room? Room, Luminaire[] Lights, IReadOnlyList<InteriorElement> Elements,
        IReadOnlyList<CalculationSurface> Surfaces, ProjectMaterials Materials, PlanUnderlay? Underlay, int SelectedSurface, long Id);

    public Room Room => RoomOrNull ?? throw new InvalidOperationException("Сначала постройте помещение.");
    public Room? RoomOrNull { get; private set; } = room;
    public IReadOnlyList<Luminaire> Lights => _lights;
    public IReadOnlyList<InteriorElement> Elements { get; private set; } = [];
    public IReadOnlyList<CalculationSurface> Surfaces { get; private set; } = [];
    public PlanUnderlay? Underlay { get; private set; }
    public int SelectedSurface { get; private set; } = -1;
    public ReflectionQuality SelectedReflectionQuality { get; private set; }
    public CalculationGrid? ResultGrid { get; private set; }
    public IlluminanceResult? CalculationResult { get; private set; }
    public double[,]? Result => CalculationResult?.Total;
    public int Revision { get; private set; }
    public long StateId { get; private set; }
    public long SavedStateId { get; private set; }
    public bool IsDirty => StateId != SavedStateId;
    public bool CanUndo => _undo.Count > 0;
    internal Guid SceneVersion { get; private set; } = Guid.NewGuid();
    internal bool HasActiveGesture => _gestureStart is not null;

    public LightingProject SnapshotProject() => new(RoomOrNull, [.. _lights])
    {
        Elements = Elements,
        Surfaces = Surfaces,
        Materials = Materials,
        Underlay = Underlay
    };

    public async Task<bool> SaveAsync(IProjectFile file, string path)
    {
        var snapshot = SnapshotProject();
        var stateId = StateId;
        await file.SaveAsync(path, snapshot);
        MarkSaved(stateId);
        return !IsDirty;
    }

    public async Task<double[,]?> CalculateAsync(CancellationToken cancellation, IProgress<int>? progress = null)
    {
        var room = Room;
        var lights = _lights.ToArray();
        var elements = Elements;
        var materials = Materials;
        var revision = Revision;
        var quality = SelectedReflectionQuality;
        var grid = ActiveCalculationGrid();
        var result = await Task.Run(() =>
        {
            cancellation.ThrowIfCancellationRequested();
            using var visibility = visibilityFactory?.Create(room, elements, cancellation);
            var reflectance = materials.ReflectanceBySurface();
            DiffuseReflections? reflections = null;
            if (lights.Length > 0 && reflectance.Count > 0)
            {
                if (visibility is not IRayIntersections intersections)
                    throw new RayVisibilityException("Для расчёта отражений требуется трассировка лучей в Intel Embree 4.");

                reflections = DiffuseReflections.Prepare(room, lights, intersections, reflectance,
                    PhotonMappingSettings.For(quality), cancellation);
            }

            return Illuminance.CalculateWithReflections(room, lights, grid, visibility, progress, reflections, cancellation);
        }, cancellation);
        return !cancellation.IsCancellationRequested && TryPublishResult(revision, result, grid) ? result.Total : null;
    }

    private void MarkSaved(long stateId) => SavedStateId = stateId;

    public void BeginGesture() => _gestureStart ??= Capture();

    public void EndGesture()
    {
        if (_gestureStart is not { } start)
            return;

        _gestureStart = null;
        if (start.Id == StateId)
            return;
        if (ReferenceEquals(RoomOrNull, start.Room) && ReferenceEquals(Elements, start.Elements) &&
            ReferenceEquals(Surfaces, start.Surfaces) && ReferenceEquals(Materials, start.Materials) && Equals(Underlay, start.Underlay) &&
            _lights.SequenceEqual(start.Lights))
        {
            StateId = start.Id;
            return;
        }

        _undo.Push(start);
    }

    public bool TryUndo()
    {
        EndGesture();
        if (!_undo.TryPop(out var previous))
            return false;

        RoomOrNull = previous.Room;
        Elements = previous.Elements;
        Materials = previous.Materials;
        Underlay = previous.Underlay;
        if (!ReferenceEquals(Surfaces, previous.Surfaces))
        {
            Surfaces = previous.Surfaces;
            SelectedSurface = previous.SelectedSurface;
        }

        _lights.Clear();
        _lights.AddRange(previous.Lights);
        StateId = previous.Id;
        SceneVersion = Guid.NewGuid();
        InvalidateResult();
        return true;
    }

    private SceneState Capture() => new(RoomOrNull, [.. _lights], Elements, Surfaces, Materials, Underlay, SelectedSurface, StateId);

    public void ImportUnderlay(PlanUnderlay underlay)
    {
        ArgumentNullException.ThrowIfNull(underlay);
        EndGesture();
        RecordEdit();
        RoomOrNull = null;
        _lights.Clear();
        Elements = [];
        Surfaces = [];
        Materials = ProjectMaterials.Empty;
        Underlay = underlay;
        SelectedSurface = -1;
        InvalidateResult();
    }

    public bool SetUnderlay(PlanUnderlay? underlay)
    {
        if (underlay is not null && (!double.IsFinite(underlay.OffsetX) || !double.IsFinite(underlay.OffsetY) ||
            !double.IsFinite(underlay.Rotation)))
        {
            throw new ArgumentException("Положение подложки должно быть конечным.");
        }

        if (Equals(Underlay, underlay))
            return false;
        RecordEdit();
        Underlay = underlay;
        return true;
    }

    private void RecordEdit()
    {
        if (_gestureStart is null)
            _undo.Push(Capture());
        StateId = ++_nextStateId;
        SceneVersion = Guid.NewGuid();
    }

    public bool TryApplyOutline(IEnumerable<RoomPoint> vertices, double height, out string? error,
        OutlineVertexChange? change = null)
    {
        Room candidate;
        try
        {
            candidate = new Room(vertices, height);
        }
        catch (ArgumentException exception)
        {
            error = exception.Message;
            return false;
        }

        if (RoomOrNull is null)
        {
            RecordEdit();
            RoomOrNull = candidate;
            InvalidateResult();
            error = null;
            return true;
        }

        if (_lights.Any(light => !candidate.Contains(light.Position)))
        {
            error = "Новый контур оставляет светильник за пределами помещения.";
            return false;
        }

        if (_lights.Any(light => light.Placement.Height > candidate.Height))
        {
            error = "Новый потолок находится ниже светильника с фиксированной высотой.";
            return false;
        }

        if (candidate.Height != Room.Height || !candidate.Vertices.SequenceEqual(Room.Vertices))
        {
            var elements = new InteriorElement[Elements.Count];
            for (var i = 0; i < elements.Length; i++)
            {
                if (Elements[i] is not WallOpening opening)
                {
                    elements[i] = Elements[i];
                    continue;
                }

                var original = Room.Wall(opening.Wall);
                var wall = Enumerable.Range(0, candidate.Vertices.Count).FirstOrDefault(index =>
                {
                    var span = candidate.Wall(index);
                    return span == original || span.Start == original.End && span.End == original.Start;
                }, -1);
                if (wall < 0)
                {
                    error = "Сначала измените или удалите проём на изменяемой стене.";
                    return false;
                }

                var offset = candidate.Wall(wall) == original
                    ? opening.Offset
                    : original.Length - (opening.Offset + opening.Width);
                elements[i] = opening with { Wall = wall, Offset = offset };
            }

            error = InteriorGeometry.Validate(candidate, elements);
            if (error is not null)
                return false;

            var (updatedRoom, updatedMaterials) = TransferWallMaterials(candidate, change);
            RecordEdit();
            RoomOrNull = updatedRoom;
            Materials = updatedMaterials;
            Elements = Array.AsReadOnly(elements);
            InvalidateResult();
        }

        error = null;
        return true;
    }

    public bool TrySetElement(int? index, InteriorElement element, out string? error)
    {
        var elements = Elements.ToList();
        if (element is MaterialElement added && !(index is { } current && Elements[current] is MaterialElement) &&
            (added.SurfaceId == Guid.Empty || PhysicalSurfaces.Ids(Room, Elements).Contains(added.SurfaceId)))
        {
            error = "Идентификатор поверхности уже используется или некорректен.";
            return false;
        }

        if (index is { } existing)
        {
            if (element is MaterialElement replacement && Elements[existing] is MaterialElement original)
                element = replacement with { SurfaceId = original.SurfaceId };
            elements[existing] = element;
        }
        else
        {
            elements.Add(element);
        }

        error = InteriorGeometry.Validate(Room, elements);
        if (error is not null)
            return false;

        if (index is null || element != Elements[index.Value])
        {
            RecordEdit();
            if (index is { } removed && Elements[removed] is MaterialElement previous && element is not MaterialElement)
                RemoveMaterialAssignment(previous.SurfaceId);
            Elements = elements.AsReadOnly();
            InvalidateResult();
        }

        return true;
    }

    public bool TrySetPartitionOpening(int partitionIndex, int? openingIndex, OpeningCut opening, out string? error)
    {
        var partition = (Partition)Elements[partitionIndex];
        var openings = partition.Openings;
        if (openingIndex is { } index && openings[index] == opening)
        {
            error = null;
            return true;
        }

        return TrySetElement(partitionIndex, partition with
        {
            Openings = openingIndex is { } existing ? openings.SetItem(existing, opening) : openings.Add(opening)
        }, out error);
    }

    public void RemovePartitionOpening(int partitionIndex, int openingIndex)
    {
        var partition = (Partition)Elements[partitionIndex];
        var elements = Elements.ToList();
        elements[partitionIndex] = partition with { Openings = partition.Openings.RemoveAt(openingIndex) };
        RecordEdit();
        Elements = elements.AsReadOnly();
        InvalidateResult();
    }

    public void RemoveElement(int index)
    {
        var elements = Elements.ToList();
        elements.RemoveAt(index);
        RecordEdit();
        if (Elements[index] is MaterialElement removed)
            RemoveMaterialAssignment(removed.SurfaceId);
        Elements = elements.AsReadOnly();
        InvalidateResult();
    }

    public bool TryAddLight(Photometry distribution)
    {
        var point = Room.InteriorPoint();
        return TryAddLight(distribution, new Vector2((float)point.X, (float)point.Y));
    }

    public bool TryAddLight(Photometry distribution, Vector2 position)
    {
        if (!Room.Contains(position))
            return false;

        RecordEdit();
        _lights.Add(new Luminaire(position, distribution));
        InvalidateResult();
        return true;
    }

    public bool TryMoveLight(int index, Vector2 position, bool snapToGrid = true)
    {
        var snapped = snapToGrid ? new Vector2((float)PlanSnap.Round(position.X), (float)PlanSnap.Round(position.Y)) : position;
        if (!Room.Contains(snapped) || snapped == _lights[index].Position)
            return false;

        RecordEdit();
        _lights[index] = _lights[index] with { Position = snapped };
        InvalidateResult();
        return true;
    }

    public bool TrySetLightPlacement(int index, LuminairePlacement placement, out string? error)
    {
        return TrySetLightProperties(index, _lights[index].Position, placement, out error);
    }

    public bool TrySetLightProperties(int index, Vector2 position, LuminairePlacement placement, out string? error)
    {
        error = ValidateLightProperties(Room, position, placement);
        if (error is not null)
            return false;

        placement = placement.Normalize();
        if (_lights[index].Placement == placement && _lights[index].Position == position)
            return false;

        RecordEdit();
        _lights[index] = _lights[index] with { Position = position, Placement = placement };
        InvalidateResult();
        return true;
    }

    internal static string? ValidateLightProperties(Room room, Vector2 position, LuminairePlacement placement)
    {
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !room.Contains(position))
            return "Координаты светильника должны находиться внутри помещения или на его границе.";
        return placement.Validate(room.Height);
    }

    internal void ApplyLightBatch(IReadOnlyList<Luminaire> lights)
    {
        RecordEdit();
        _lights.Clear();
        _lights.AddRange(lights);
        InvalidateResult();
    }

    public void RemoveLight(int index)
    {
        RecordEdit();
        _lights.RemoveAt(index);
        InvalidateResult();
    }

    private CalculationGrid ActiveCalculationGrid() => SelectedSurface < 0
        ? CalculationGrid.WorkPlane(Room)
        : Surfaces[SelectedSurface].CreateGrid();

    public bool SelectReflectionQuality(ReflectionQuality quality)
    {
        if (SelectedReflectionQuality == quality)
            return false;

        SelectedReflectionQuality = quality;
        InvalidateResult();
        return true;
    }

    public void SelectSurface(int index)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(index, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Surfaces.Count);
        if (SelectedSurface == index)
            return;

        SelectedSurface = index;
        InvalidateResult();
    }

    public bool TrySetSurface(int? index, CalculationSurface surface, out string? error)
    {
        error = surface.Validate();
        if (error is not null)
            return false;

        var surfaces = Surfaces.ToList();
        var target = index ?? surfaces.Count;
        if (index is null)
        {
            surfaces.Add(surface);
        }
        else if (surfaces[target] == surface)
        {
            SelectSurface(target);
            return true;
        }
        else
        {
            surfaces[target] = surface;
        }

        RecordEdit();
        Surfaces = surfaces.AsReadOnly();
        SelectedSurface = target;
        InvalidateResult();
        return true;
    }

    public void RemoveSurface(int index)
    {
        var surfaces = Surfaces.ToList();
        surfaces.RemoveAt(index);
        RecordEdit();
        Surfaces = surfaces.AsReadOnly();
        if (SelectedSurface == index)
            SelectedSurface = -1;
        else if (SelectedSurface > index)
            SelectedSurface--;
        InvalidateResult();
    }

    public void Replace(Room? replacement, IEnumerable<Luminaire> lights, IEnumerable<InteriorElement>? elements = null,
        IEnumerable<CalculationSurface>? surfaces = null, ProjectMaterials? materials = null, PlanUnderlay? underlay = null)
    {
        var snapshot = lights.ToArray();
        var elementSnapshot = elements?.ToArray() ?? [];
        var surfaceSnapshot = surfaces?.ToArray() ?? [];
        _undo.Clear();
        _gestureStart = null;
        StateId = ++_nextStateId;
        SceneVersion = Guid.NewGuid();
        MarkSaved(StateId);
        RoomOrNull = replacement;
        Elements = Array.AsReadOnly(elementSnapshot);
        Surfaces = Array.AsReadOnly(surfaceSnapshot);
        Materials = materials ?? ProjectMaterials.Empty;
        Underlay = underlay;
        SelectedSurface = -1;
        _lights.Clear();
        _lights.AddRange(snapshot);
        InvalidateResult();
    }

    public bool TryPublishResult(int revision, double[,] result, CalculationGrid? grid = null) =>
        TryPublishResult(revision, IlluminanceResult.FromDirect(result), grid);

    private bool TryPublishResult(int revision, IlluminanceResult result, CalculationGrid? grid)
    {
        if (revision != Revision)
            return false;

        ResultGrid = grid ?? ActiveCalculationGrid();
        CalculationResult = result;
        return true;
    }

    private void InvalidateResult()
    {
        Revision++;
        CalculationResult = null;
        ResultGrid = null;
    }
}
