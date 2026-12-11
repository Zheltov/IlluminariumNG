using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed record CatalogMaterial(string Name, RgbReflectance Reflectance);

internal interface IMaterialCatalogStore
{
    IReadOnlyList<CatalogMaterial> Load();
    bool Add(CatalogMaterial material);
}

internal sealed class MaterialCatalogViewModel(IMaterialCatalogStore store) : IDisposable
{
    private IReadOnlyList<CatalogMaterial> _materials = [];
    private readonly SemaphoreSlim _operations = new(1, 1);

    public async Task Load()
    {
        await _operations.WaitAsync();
        try
        {
            _materials = await Task.Run(store.Load);
        }
        finally
        {
            _operations.Release();
        }
    }

    public IReadOnlyList<CatalogMaterial> Matches(string query)
    {
        query = query.Trim();
        return [.. _materials.Where(material => material.Name.Contains(query, StringComparison.OrdinalIgnoreCase))];
    }

    public async Task Save(CatalogMaterial material)
    {
        await _operations.WaitAsync();
        try
        {
            await Task.Run(() => store.Add(material));
            if (!_materials.Contains(material))
                _materials = [.. _materials, material];
        }
        finally
        {
            _operations.Release();
        }
    }

    public void Dispose()
    {
        _operations.Dispose();
    }
}
