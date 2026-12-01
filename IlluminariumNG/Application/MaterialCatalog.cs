using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed record CatalogMaterial(string Name, RgbReflectance Reflectance);

internal interface IMaterialCatalogStore
{
    IReadOnlyList<CatalogMaterial> Load();
    bool Add(CatalogMaterial material);
}

internal sealed class MaterialCatalogViewModel(IMaterialCatalogStore store)
{
    private IReadOnlyList<CatalogMaterial> _materials = [];

    public async Task Load() => _materials = await Task.Run(store.Load);

    public IReadOnlyList<CatalogMaterial> Matches(string query)
    {
        query = query.Trim();
        return _materials.Where(material => material.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    public async Task Save(CatalogMaterial material)
    {
        await Task.Run(() => store.Add(material));
        if (!_materials.Contains(material))
            _materials = [.. _materials, material];
    }
}
