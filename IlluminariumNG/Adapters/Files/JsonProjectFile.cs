using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Files;

internal sealed class JsonProjectFile : IProjectFile
{
    private const int Version = 11;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private sealed record LegacyProjectData(double Width, double Depth, LightData?[]? Lights);
    private sealed record ProjectData(int FormatVersion, double Height, VertexData?[]? Vertices, LightData?[]? Lights,
        ElementData?[]? Elements, SurfaceData?[]? Surfaces, Guid[]? WallIds,
        MaterialData?[]? Materials, AssignmentData?[]? MaterialAssignments, UnderlayData? Underlay = null);
    private sealed record UnderlayData(double? OffsetX, double? OffsetY, double? Rotation, bool? Visible,
        UnderlayPrimitiveData?[]? Primitives);
    private sealed record UnderlayPrimitiveData(string? Type, VertexData? A, VertexData? B, VertexData? C,
        double? StartAngle, double? SweepAngle);
    private sealed record MaterialData(Guid? Id, string? Name, double? R, double? G, double? B);
    private sealed record AssignmentData(Guid? SurfaceId, Guid? MaterialId);
    private sealed record SurfaceData(string? Name, double? X, double? Y, double? Z, double? Width,
        double? Length, bool? IsVertical, double? Azimuth, double? Step);
    private sealed record ElementData(string? Type, double? Height, int? Wall = null,
        double? Offset = null, double? Width = null, double? Bottom = null,
        VertexData? Start = null, VertexData? End = null, OpeningData?[]? Openings = null,
        Guid? SurfaceId = null);
    private sealed record OpeningData(double? Offset, double? Width, double? Bottom, double? Height);
    private sealed record VertexData(double? X, double? Y);
    private sealed record LightData(float? X, float? Y, double[]? Vertical, double[]? Horizontal, double[]?[]? Candela,
        PhotometricType Type = PhotometricType.C, PlacementData? Placement = null);
    private sealed record PlacementData(double? Height, double? Azimuth, double? Tilt, double? Roll);

    public async Task<LightingProject> ReadAsync(Stream stream)
    {
        try
        {
            return await ReadProjectAsync(stream).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new FormatException("Повреждён файл проекта: некорректный JSON или структура данных.", ex);
        }
    }

    private static async Task<LightingProject> ReadProjectAsync(Stream stream)
    {
        using var document = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("formatVersion", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var number))
        {
            throw new FormatException("В файле отсутствует корректная версия формата проекта.");
        }

        Room? room;
        LightData?[]? lightData;
        InteriorElement[] elements = [];
        CalculationSurface[] surfaces = [];
        var materials = ProjectMaterials.Empty;
        PlanUnderlay? underlay = null;
        switch (number)
        {
            case 1:
                var legacy = root.Deserialize<LegacyProjectData>(JsonOptions)!;
                if (!(legacy.Width is >= 2 and <= 30 && legacy.Depth is >= 2 and <= 30))
                    throw new FormatException("Некорректные размеры помещения.");
                room = new Room(legacy.Width, legacy.Depth);
                lightData = legacy.Lights;
                break;
            case 2:
            case 3:
            case 4:
            case 5:
            case 6:
            case 7:
            case 9:
            case 10:
            case Version:
                var data = root.Deserialize<ProjectData>(JsonOptions)!;
                if (number == Version && data.Vertices is null)
                {
                    if (data.Height != 0 || data.Lights is not { Length: 0 } || data.Elements is not { Length: 0 } ||
                        data.Surfaces is not { Length: 0 } || data.WallIds is not { Length: 0 } ||
                        data.Materials is not { Length: 0 } || data.MaterialAssignments is not { Length: 0 })
                    {
                        throw new FormatException("Пустая сцена содержит объекты помещения.");
                    }

                    room = null;
                    lightData = data.Lights;
                    if (data.Underlay is { } emptyUnderlay)
                        underlay = ReadUnderlay(emptyUnderlay);
                    break;
                }

                if (data.Vertices is null || data.Vertices.Any(p => p?.X is null || p.Y is null))
                    throw new FormatException("Некорректные вершины помещения.");
                try
                {
                    room = new Room(data.Vertices.Select(p => new RoomPoint(p!.X!.Value, p.Y!.Value)), data.Height);
                }
                catch (ArgumentException error)
                {
                    throw new FormatException(error.Message, error);
                }

                if (number >= 3)
                {
                    if (data.Elements is null)
                        throw new FormatException("В файле отсутствует список элементов помещения.");
                    elements = [.. data.Elements.Select(element => ReadElement(element, number))];
                    var error = InteriorGeometry.Validate(room, elements);
                    if (error is not null)
                        throw new FormatException(error);
                }

                if (number >= 7)
                {
                    if (data.Surfaces is null)
                        throw new FormatException("В файле отсутствует список расчётных поверхностей.");
                    surfaces = [.. data.Surfaces.Select(ReadSurface)];
                }

                if (number >= 9)
                {
                    if (data.WallIds is not { } wallIds || wallIds.Length != room.Vertices.Count)
                        throw new FormatException("Некорректный список идентификаторов стен.");
                    room = room.WithWallIds([.. wallIds]);
                    materials = ReadMaterials(data, room, elements);
                }

                if (number >= 10 && data.Underlay is { } underlayData)
                    underlay = ReadUnderlay(underlayData);

                lightData = data.Lights;
                break;
            default:
                throw new FormatException($"Версия формата проекта {number} не поддерживается.");
        }

        if (lightData is null)
            throw new FormatException("Некорректный список светильников.");

        var lights = new Luminaire[lightData.Length];
        for (var i = 0; i < lights.Length; i++)
            lights[i] = ReadLight(room ?? throw new FormatException("Светильник без помещения."), lightData[i], i + 1, number);
        return new LightingProject(room, lights)
        {
            Elements = Array.AsReadOnly(elements),
            Surfaces = Array.AsReadOnly(surfaces),
            Materials = materials,
            Underlay = underlay
        };
    }

    private static CalculationSurface ReadSurface(SurfaceData? data)
    {
        if (data is not
            {
                Name: string name, X: double x, Y: double y, Z: double z, Width: double width,
                Length: double length, IsVertical: bool vertical, Azimuth: double azimuth, Step: double step
            })
        {
            throw new FormatException("Некорректное описание расчётной поверхности.");
        }

        var surface = new CalculationSurface(name, new(x, y, z), width, length, vertical, azimuth, step);
        if (surface.Validate() is { } error)
            throw new FormatException($"Расчётная поверхность «{name}». {error}");
        return surface;
    }

    private static ProjectMaterials ReadMaterials(ProjectData data, Room room, InteriorElement[] elements)
    {
        if (data.Materials is not { } definitions || data.MaterialAssignments is not { } assignments)
            throw new FormatException("В файле отсутствуют материалы или назначения поверхностям.");

        var surfaces = new HashSet<Guid>();
        foreach (var id in PhysicalSurfaces.Ids(room, elements))
        {
            if (id == Guid.Empty || !surfaces.Add(id))
                throw new FormatException("Некорректный или повторяющийся идентификатор поверхности.");
        }

        var materialIds = new HashSet<Guid>();
        var materials = ImmutableArray.CreateBuilder<SurfaceMaterial>(definitions.Length);
        foreach (var entry in definitions)
        {
            if (entry is not { Id: Guid id, Name: string name, R: double r, G: double g, B: double b })
                throw new FormatException("Некорректное описание материала.");
            var material = new SurfaceMaterial(id, name, new(r, g, b));
            if (material.Validate() is { } error)
                throw new FormatException(error);
            if (!materialIds.Add(id))
                throw new FormatException("Повторяющийся идентификатор материала.");
            materials.Add(material);
        }

        var result = ImmutableDictionary.CreateBuilder<Guid, Guid>();
        foreach (var entry in assignments)
        {
            if (entry is not { SurfaceId: Guid surface, MaterialId: Guid material } ||
                !surfaces.Contains(surface) || !materialIds.Contains(material) || !result.TryAdd(surface, material))
            {
                throw new FormatException("Некорректное или повторяющееся назначение материала поверхности.");
            }
        }

        return new ProjectMaterials(materials.MoveToImmutable(), result.ToImmutable());
    }

    private static Guid ReadSurfaceId(Guid? id, int version) => version < 9
        ? Guid.NewGuid()
        : id ?? throw new FormatException("В файле отсутствует идентификатор поверхности элемента.");

    private static InteriorElement ReadElement(ElementData? data, int version) => data switch
    {
        {
            Type: "opening", Height: double height, Wall: int wall, Offset: double offset,
            Width: double width, Bottom: double bottom
        } => new WallOpening(wall, offset, width, bottom, height),
        {
            Type: "partition", Height: double height, Start: { X: double x1, Y: double y1 },
            End: { X: double x2, Y: double y2 }
        } => new Partition(new(x1, y1), new(x2, y2), height)
        {
            Openings = version >= 4 ? ReadOpenings(data.Openings) : [],
            SurfaceId = ReadSurfaceId(data.SurfaceId, version)
        },
        {
            Type: "obstacle", Height: double height, Start: { X: double x1, Y: double y1 },
            End: { X: double x2, Y: double y2 }
        } => new BoxObstacle(new(x1, y1), new(x2, y2), height)
        {
            SurfaceId = ReadSurfaceId(data.SurfaceId, version)
        },
        _ => throw new FormatException("Некорректное описание элемента помещения.")
    };

    private static ImmutableArray<OpeningCut> ReadOpenings(OpeningData?[]? openings)
    {
        if (openings is null)
            throw new FormatException("В файле отсутствует список проёмов перегородки.");
        return [.. openings.Select(opening => opening is
            { Offset: double offset, Width: double width, Bottom: double bottom, Height: double height }
            ? new OpeningCut(offset, width, bottom, height)
            : throw new FormatException("Некорректные параметры проёма в перегородке."))];
    }

    private static ElementData WriteElement(InteriorElement element) => element switch
    {
        WallOpening opening => new("opening", opening.Height, opening.Wall, opening.Offset, opening.Width, opening.Bottom),
        Partition partition => new("partition", partition.Height,
            Start: new(partition.Start.X, partition.Start.Y), End: new(partition.End.X, partition.End.Y),
            Openings: [.. partition.Openings.Select(cut => new OpeningData(cut.Offset, cut.Width, cut.Bottom, cut.Height))],
            SurfaceId: partition.SurfaceId),
        BoxObstacle obstacle => new("obstacle", obstacle.Height,
            Start: new(obstacle.First.X, obstacle.First.Y), End: new(obstacle.Opposite.X, obstacle.Opposite.Y),
            SurfaceId: obstacle.SurfaceId),
        _ => throw new ArgumentException("Неизвестный тип элемента помещения.", nameof(element))
    };

    private static PlanUnderlay ReadUnderlay(UnderlayData data)
    {
        if (data is not
            {
                OffsetX: double x, OffsetY: double y, Rotation: double rotation, Visible: bool visible,
                Primitives: { Length: > 0 and <= 1_000_000 } primitives
            } ||
            !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(rotation))
        {
            throw new FormatException("Некорректные параметры подложки.");
        }

        static RoomPoint Point(VertexData? point)
        {
            return point is { X: double px, Y: double py } &&
            double.IsFinite(px) && double.IsFinite(py) ? new(px, py) :
            throw new FormatException("Некорректные координаты подложки.");
        }

        var items = primitives.Select(item => item switch
        {
            { Type: "line" } => (UnderlayPrimitive)new UnderlayLine(Point(item.A), Point(item.B)),
            { Type: "arc", StartAngle: double start, SweepAngle: double sweep } when
                double.IsFinite(start) && double.IsFinite(sweep) && Math.Abs(sweep) <= 2 * Math.PI =>
                new UnderlayArc(Point(item.A), Point(item.B), Point(item.C), start, sweep),
            _ => throw new FormatException("Некорректный элемент подложки.")
        });
        return new([.. items], x, y, rotation, visible);
    }

    private static UnderlayData? WriteUnderlay(PlanUnderlay? underlay)
    {
        if (underlay is null)
            return null;
        static VertexData Point(RoomPoint point)
        {
            return new(point.X, point.Y);
        }

        var primitives = underlay.Primitives.Select(item => item switch
        {
            UnderlayLine line => new UnderlayPrimitiveData("line", Point(line.Start), Point(line.End), null, null, null),
            UnderlayArc arc => new UnderlayPrimitiveData("arc", Point(arc.Center), Point(arc.AxisX), Point(arc.AxisY),
                arc.StartAngle, arc.SweepAngle),
            _ => throw new ArgumentException("Неизвестный элемент подложки.")
        }).ToArray();
        return new(underlay.OffsetX, underlay.OffsetY, underlay.Rotation, underlay.Visible, primitives);
    }

    private static Luminaire ReadLight(Room room, LightData? data, int number, int version)
    {
        if (data?.X is not float x || data.Y is not float y ||
            !(version == 1
                ? x >= 0.25f && x <= (float)room.Width - 0.25f && y >= 0.25f && y <= (float)room.Depth - 0.25f
                : room.Contains(new Vector2(x, y))))
        {
            throw new FormatException($"Некорректные координаты светильника {number}.");
        }

        if (data.Vertical is not { Length: >= 2 } vertical || data.Horizontal is not { Length: >= 1 } horizontal ||
            !Photometry.HasValidAngles(data.Type, vertical, horizontal) ||
            data.Candela is not { } rows || rows.Length != horizontal.Length)
        {
            throw new FormatException($"Некорректная фотометрия светильника {number}.");
        }

        var candela = new double[rows.Length][];
        for (var i = 0; i < rows.Length; i++)
        {
            if (rows[i] is not { } row || row.Length != vertical.Length ||
                row.Any(value => !double.IsFinite(value) || value < 0))
            {
                throw new FormatException($"Некорректная таблица силы света светильника {number}.");
            }

            candela[i] = row;
        }

        var placement = default(LuminairePlacement);
        if (version >= 6)
        {
            if (data.Placement is not { Azimuth: double azimuth, Tilt: double tilt, Roll: double roll } pose)
                throw new FormatException($"Отсутствуют параметры светильника {number}.");
            placement = new LuminairePlacement(pose.Height, azimuth, tilt, roll);
            if (placement.Validate(room.Height) is { } error)
                throw new FormatException($"Светильник {number}. {error}");
            placement = placement.Normalize();
        }

        return new Luminaire(new Vector2(x, y), new Photometry(vertical, horizontal, candela, data.Type), placement);
    }

    public static Task WriteAsync(Stream stream, LightingProject project)
    {
        var lights = project.Lights.Select(light => new LightData(light.Position.X, light.Position.Y,
            light.Distribution.Vertical, light.Distribution.Horizontal, light.Distribution.Candela, light.Distribution.Type,
            new PlacementData(light.Placement.Height, light.Placement.Azimuth, light.Placement.Tilt,
                light.Placement.Roll))).ToArray();
        var vertices = project.Room?.Vertices.Select(p => new VertexData(p.X, p.Y)).ToArray();
        var surfaces = project.Surfaces.Select(surface => new SurfaceData(surface.Name, surface.Origin.X, surface.Origin.Y,
            surface.Origin.Z, surface.Width, surface.Length, surface.IsVertical, surface.Azimuth, surface.Step)).ToArray();
        var materials = project.Materials.Definitions.Select(material => new MaterialData(material.Id, material.Name,
            material.Reflectance.R, material.Reflectance.G, material.Reflectance.B)).ToArray();
        var assignments = project.Materials.Assignments.OrderBy(entry => entry.Key)
            .Select(entry => new AssignmentData(entry.Key, entry.Value)).ToArray();
        return JsonSerializer.SerializeAsync(stream,
            new ProjectData(Version, project.Room?.Height ?? 0, vertices, lights,
                [.. project.Elements.Select(WriteElement)], surfaces,
                project.Room is { } room ? [.. room.WallIds] : [], materials, assignments, WriteUnderlay(project.Underlay)), JsonOptions);
    }

    public async Task SaveAsync(string path, LightingProject project)
    {
        path = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".lighting-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, bufferSize: 4096, useAsync: true))
            {
                created = true;
                await WriteAsync(stream, project).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (created)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
