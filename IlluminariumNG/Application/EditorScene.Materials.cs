using System.Collections.Immutable;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal enum OutlineVertexEdit { Move, Insert, Remove }

// For insertion, Index denotes the wall split by the new vertex.
internal readonly record struct OutlineVertexChange(OutlineVertexEdit Edit, int Index);

internal sealed partial class EditorScene
{
    public ProjectMaterials Materials { get; private set; } = ProjectMaterials.Empty;

    public bool TrySetMaterial(Guid? id, string name, RgbReflectance reflectance, out string? error)
    {
        var material = new SurfaceMaterial(id ?? Guid.NewGuid(), name.Trim(), reflectance);
        error = material.Validate();
        if (error is not null)
            return false;

        var definitions = Materials.Definitions;
        if (id is null)
        {
            definitions = definitions.Add(material);
        }
        else
        {
            var existing = definitions.FirstOrDefault(value => value.Id == id);
            if (existing is null)
            {
                error = "Материал не найден в проекте.";
                return false;
            }

            if (existing == material)
                return true;
            definitions = definitions.Replace(existing, material);
        }

        RecordEdit();
        Materials = Materials with { Definitions = definitions };
        InvalidateResult();
        return true;
    }

    public bool TryAssignMaterial(Guid surface, Guid? material, out string? error)
    {
        error = null;
        if (!PhysicalSurfaces.Ids(Room, Elements).Contains(surface))
        {
            error = "Поверхность не найдена в проекте.";
            return false;
        }

        if (material is { } id && !Materials.Definitions.Any(value => value.Id == id))
        {
            error = "Материал не найден в проекте.";
            return false;
        }

        if (Materials.AssignedTo(surface) == material)
            return true;

        RecordEdit();
        var assignments = material is { } assigned
            ? Materials.Assignments.SetItem(surface, assigned)
            : Materials.Assignments.Remove(surface);
        Materials = Materials with { Assignments = assignments };
        InvalidateResult();
        return true;
    }

    public bool TryImportAndAssignMaterial(Guid surface, CatalogMaterial sample, out string? error)
    {
        if (!PhysicalSurfaces.Ids(Room, Elements).Contains(surface))
        {
            error = "Поверхность не найдена в проекте.";
            return false;
        }

        var candidate = new SurfaceMaterial(Guid.NewGuid(), sample.Name?.Trim() ?? "", sample.Reflectance);
        error = candidate.Validate();
        if (error is not null)
            return false;

        bool Matches(SurfaceMaterial material)
        {
            return material.Name == candidate.Name && material.Reflectance == candidate.Reflectance;
        }

        var assigned = Materials.AssignedTo(surface);
        if (Materials.Definitions.Any(material => material.Id == assigned && Matches(material)))
            return true;

        var existing = Materials.Definitions.FirstOrDefault(Matches);
        var definition = existing ?? candidate;
        var definitions = existing is null ? Materials.Definitions.Add(definition) : Materials.Definitions;
        RecordEdit();
        Materials = new ProjectMaterials(definitions, Materials.Assignments.SetItem(surface, definition.Id));
        InvalidateResult();
        return true;
    }

    private void RemoveMaterialAssignment(Guid surface)
    {
        if (Materials.Assignments.ContainsKey(surface))
            Materials = Materials with { Assignments = Materials.Assignments.Remove(surface) };
    }

    private (Room Room, ProjectMaterials Materials) TransferWallMaterials(Room candidate, OutlineVertexChange? change)
    {
        if (change is { Edit: OutlineVertexEdit.Move })
            return (candidate.WithWallIds(Room.WallIds), Materials);

        var ids = candidate.WallIds.ToBuilder();
        var assignments = Materials.Assignments.RemoveRange(Room.WallIds).ToBuilder();

        void CopyWall(int oldWall, int newWall, bool reuseId = true)
        {
            var oldId = Room.WallIds[oldWall];
            if (reuseId)
                ids[newWall] = oldId;
            if (Materials.Assignments.TryGetValue(oldId, out var material))
                assignments[ids[newWall]] = material;
        }

        if (change is { Edit: OutlineVertexEdit.Insert, Index: var split })
        {
            for (var wall = 0; wall < ids.Count; wall++)
                CopyWall(wall <= split ? wall : wall - 1, wall, reuseId: wall != split + 1);
        }
        else if (change is { Edit: OutlineVertexEdit.Remove, Index: var removed })
        {
            var previous = (removed + Room.WallIds.Length - 1) % Room.WallIds.Length;
            for (var wall = 0; wall < ids.Count; wall++)
            {
                var oldWall = wall < removed ? wall : wall + 1;
                if (oldWall != previous)
                    CopyWall(oldWall, wall);
                else if (Materials.AssignedTo(Room.WallIds[previous]) == Materials.AssignedTo(Room.WallIds[removed]))
                    CopyWall(previous, wall, reuseId: false);
            }
        }
        else
        {
            var oldWalls = Enumerable.Range(0, Room.WallIds.Length).ToDictionary(Room.Wall);
            for (var wall = 0; wall < ids.Count; wall++)
            {
                var span = candidate.Wall(wall);
                if (oldWalls.TryGetValue(span, out var oldWall) ||
                    oldWalls.TryGetValue(new WallSpan(span.End, span.Start), out oldWall))
                {
                    CopyWall(oldWall, wall);
                }
            }
        }

        return (candidate.WithWallIds(ids.ToImmutable()), Materials with { Assignments = assignments.ToImmutable() });
    }
}
