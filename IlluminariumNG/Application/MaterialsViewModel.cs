using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed class MaterialsViewModel(EditorScene scene)
{
    public Guid? SelectedSurface { get; private set; }
    public IReadOnlyList<SurfaceMaterial> Materials => scene.Materials.Definitions;
    public Guid? AssignedMaterial => SelectedSurface is { } id ? scene.Materials.AssignedTo(id) : null;

    public void SelectSurface(Guid? surface) => SelectedSurface = surface;

    public IEnumerable<(Guid Id, string Name, Guid? Material)> Surfaces()
    {
        if (scene.RoomOrNull is null)
            yield break;
        yield return Surface(PhysicalSurfaces.Floor, "Пол");
        yield return Surface(PhysicalSurfaces.Ceiling, "Потолок");
        for (var index = 0; index < scene.Room.WallIds.Length; index++)
            yield return Surface(scene.Room.WallIds[index], $"Стена {index + 1}");
        for (var index = 0; index < scene.Elements.Count; index++)
        {
            if (scene.Elements[index] is MaterialElement element)
                yield return Surface(element.SurfaceId, element is Partition ? $"Перегородка {index + 1}" : $"Препятствие {index + 1}");
        }
    }

    public bool TrySave(Guid? material, string name, RgbReflectance rgb, out string? error) =>
        scene.TrySetMaterial(material, name, rgb, out error);

    public bool TryImport(CatalogMaterial material, out Guid id, out string? error)
    {
        var existing = Materials.FirstOrDefault(entry =>
            entry.Name == material.Name && entry.Reflectance == material.Reflectance);
        if (existing is not null)
        {
            id = existing.Id;
            error = null;
            return true;
        }

        id = Guid.Empty;
        if (!TrySave(null, material.Name, material.Reflectance, out error))
            return false;
        id = Materials[^1].Id;
        return true;
    }

    public bool TryAssign(Guid? material, out string? error)
    {
        if (SelectedSurface is { } surface)
            return scene.TryAssignMaterial(surface, material, out error);
        error = "Выберите поверхность.";
        return false;
    }

    public bool TryImportAndAssign(Guid surface, CatalogMaterial material, out string? error) =>
        scene.TryImportAndAssignMaterial(surface, material, out error);

    private (Guid Id, string Name, Guid? Material) Surface(Guid id, string name) =>
        (id, name, scene.Materials.AssignedTo(id));
}
